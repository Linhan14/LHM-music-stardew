using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private readonly IReadOnlyDictionary<MusicProvider, MusicService> services;
    private static readonly MusicProvider[] ProviderOrder = { MusicProvider.NetEase, MusicProvider.QqMusic, MusicProvider.KuGouLite };
    private readonly Action<MusicProvider> saveProvider;
    private bool choosingProvider;
    private MusicProvider providerFocus;
    private bool showProviderFocus;
    private bool ShowingMaple => choosingProvider && page != PlayerPage.Settings;
    private bool ShowingScan => !choosingProvider && accountOpen && page != PlayerPage.Settings && !SignedIn;
    private bool ShowingLoginScene => ShowingMaple || ShowingScan;
    private const float MapleZoom = 1.2f;
    private const int MapleBaseHeight = 452;
    private float MapleScale => Math.Max(1f, mapleBounds.Height / (float)MapleBaseHeight);
    private Rectangle mapleBounds;
    private MapleBackdrop? backdrop;
    internal MapleBackdrop? LoginBackdrop
    {
        get
        {
            if (!ShowingLoginScene && !EnteringGarden)
                return null;
            backdrop ??= new MapleBackdrop(warn);
            backdrop.Sharpness = EnteringGarden ? EntryProgress(1.55f, 2.95f) : 0;
            return backdrop;
        }
    }
    private bool providerSeen;
    private bool artUnavailable;
    private MapleArt? maple;
    private double providerTime;
    private float netEaseLift;
    private float qqLift;
    private float kuGouLift;
    private const double TreeSeconds = 2;
    private const double SignStart = TreeSeconds + .08;
    private const double SignEnd = SignStart + 1.0;
    private const int SignLift = 4;
    private Rectangle netEaseChoice;
    private Rectangle qqChoice;
    private Rectangle kuGouChoice;

    private MusicService ActiveService => services[config.Provider];
    private IMusicAccount account => ActiveService.Account;
    private IMusicCatalog catalog => ActiveService.Catalog;
    private bool CanStream => config.Provider != MusicProvider.None && catalog is IPlayableMusicCatalog;
    private bool SignedIn => config.Provider != MusicProvider.None && account.Profile is not null;

    private void OpenProviderPicker()
    {
        // Reverse from the visible frame, even if the player backed out mid-flight.
        // Detach the login immediately so no late result can interrupt the return.
        bool fromScan = ShowingScan && !artUnavailable;
        scanTime = fromScan ? Math.Min(scanTime, ScanSeconds) : 0;
        CloseAccountPanel();
        ReleaseSearchFocus();
        dragPosition = null;
        queueOpen = false;
        CloseSettings();
        choosingProvider = true;
        if (fromScan)
            providerTime = Math.Max(providerTime, SignEnd);
        else
        {
            providerTime = providerSeen || artUnavailable ? SignEnd : 0;
            mapleTurn = mapleVelocity = 0;
            netEaseLift = qqLift = kuGouLift = 0;
        }
        providerSeen = true;
        providerFocus = config.Provider == MusicProvider.None ? ProviderOrder[0] : config.Provider;
        showProviderFocus = false;
        Layout();
    }

    private void CloseProviderPicker()
    {
        choosingProvider = false;
        ReleaseProviderScene();
        if (SignedIn)
            Layout();
        else
            exitThisMenu();
    }

    private void ChooseProvider(MusicProvider choice)
    {
        choosingProvider = false;
        if (choice != config.Provider)
        {
            saveProvider(choice);
            ClearAccountLibrary();
        }

        SelectPage(PlayerPage.Home);
        if (!SignedIn)
            OpenAccountPanel(fromMaple: true);
        else
        {
            ReleaseProviderScene();
            Layout();
        }
    }

    private void ClickProvider(int x, int y)
    {
        if (ReturningToMaple)
        {
            scanTime = 0;
            return;
        }
        if (providerTime < SignEnd)
        {
            providerTime = SignEnd;
            return;
        }
        MusicProvider choice = ProviderAt(new Point(x, y));
        if (choice != MusicProvider.None)
            ChooseProvider(choice);
    }

    private MusicProvider ProviderAt(Point p)
    {
        // Undo the displayed tilt for both hover and clicks, including mid-turn.
        Vector2 local = Vector2.Transform(new Vector2(p.X, p.Y), MapleRotation(-mapleTurn));
        var point = new Point((int)MathF.Round(local.X), (int)MathF.Round(local.Y));
        return SignHit(netEaseChoice, point) ? MusicProvider.NetEase :
            SignHit(qqChoice, point) ? MusicProvider.QqMusic :
            SignHit(kuGouChoice, point) ? MusicProvider.KuGouLite : MusicProvider.None;
    }

    private bool SignHit(Rectangle board, Point p)
    {
        // The stationary hit area covers both the idle motion and the lifted pose.
        board.Inflate((int)MathF.Round(5 * MapleScale),
            Math.Max((int)MathF.Ceiling(SignLift * MapleScale), (44 - board.Height + 1) / 2));
        return board.Contains(p);
    }

    private void HandleProviderKey(Keys key)
    {
        if (ReturningToMaple)
        {
            if (key is Keys.Enter or Keys.Space or Keys.Escape or Keys.Tab or Keys.L)
                scanTime = 0;
            return;
        }
        if (key is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Tab)
            providerTime = Math.Max(providerTime, SignEnd);
        if (providerTime < SignEnd && key is Keys.Enter or Keys.Space)
        {
            providerTime = SignEnd;
            showProviderFocus = true;
            return;
        }
        switch (key)
        {
            case Keys.Up or Keys.Left or Keys.Down or Keys.Right or Keys.Tab:
                int step = key is Keys.Left or Keys.Up ? -1 : 1;
                int index = Array.IndexOf(ProviderOrder, providerFocus);
                providerFocus = ProviderOrder[(index + step + ProviderOrder.Length) % ProviderOrder.Length];
                showProviderFocus = true;
                break;
            case Keys.Enter: ChooseProvider(providerFocus); break;
            case Keys.Escape: CloseProviderPicker(); break;
        }
    }

    private void AdvanceProviderScene(GameTime time)
    {
        double dt = time.ElapsedGameTime.TotalSeconds;
        if (ReturningToMaple)
            scanTime = Math.Max(0, scanTime - dt);
        providerTime += dt;
        AdvanceMapleTurn((float)dt);
        float blend = 1f - MathF.Exp(-18 * (float)dt);
        MusicProvider focus = providerTime < SignEnd ? MusicProvider.None :
            showProviderFocus ? providerFocus : ProviderAt(hover);
        netEaseLift += ((focus == MusicProvider.NetEase ? 1f : 0f) - netEaseLift) * blend;
        qqLift += ((focus == MusicProvider.QqMusic ? 1f : 0f) - qqLift) * blend;
        kuGouLift += ((focus == MusicProvider.KuGouLite ? 1f : 0f) - kuGouLift) * blend;
    }

    private void ReleaseProviderScene()
    {
        gardenEntryTime = -1;
        backdrop?.Dispose();
        backdrop = null;
        maple?.Dispose();
        maple = null;
    }

    private void LayoutProviders()
    {
        // The transparent animation includes space on each side for flying pieces.
        // Keep the picture proportional and size the planks for the visible part of the crown.
        const int rowGap = 54;
        int treeHeight = Math.Max(1, Math.Min(panel.Width * 66 / 100, panel.Height));
        int treeWidth = (int)Math.Round(treeHeight * (1000d / 450));
        int boardWidth = Math.Max(104, (int)Math.Round(treeWidth * .136));
        int boardHeight = (int)Math.Round(boardWidth * .28);

        // Nest the upper sign between the lower two. In tight windows the lower
        // row can sit below the roots instead of obscuring the base of the tree.
        bool narrow = panel.Width < 440 || panel.Height < 316;
        if (narrow)
        {
            treeHeight = Math.Min(treeHeight, Math.Max(1, panel.Height - boardHeight - 6));
            treeWidth = (int)Math.Round(treeHeight * (1000d / 450));
        }
        int upper = (int)Math.Round(treeHeight * (boardWidth > treeWidth * .15 ? .735 : .714));
        int lowerLeft = Math.Max(upper + rowGap, (int)(treeHeight * (narrow ? .99 : .85)));
        int lowerRight = Math.Max(upper + rowGap, (int)(treeHeight * (narrow ? .99 : .844)));
        int y = panel.Center.Y - Math.Max(treeHeight, lowerLeft + boardHeight) / 2;
        int spread = Math.Max((int)Math.Round(treeWidth * .098), boardWidth / 2 + 9);
        int offset = (int)Math.Round(treeWidth * .176);
        int middle = Math.Min(panel.Center.X + treeWidth * 15 / 100, panel.Right - 6 - boardWidth / 2 - spread);
        mapleBounds = new Rectangle(middle - offset - treeWidth / 2, y, treeWidth, treeHeight);
        Rectangle Place(int x, int top) => new(x - boardWidth / 2, y + top, boardWidth, boardHeight);
        netEaseChoice = Place(middle - spread, lowerLeft);
        qqChoice = Place(middle, upper);
        kuGouChoice = Place(middle + spread, lowerRight);
    }

    private void DrawProviderContent(SpriteBatch b)
    {
        if (!artUnavailable)
        {
            try
            {
                maple ??= new MapleArt();
                if (ShowingScanFrames)
                    DrawScanAssembly(b, maple);
                else
                    DrawMapleScene(b, maple);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                artUnavailable = true;
                providerTime = SignEnd;
                warn($"Maple animation unavailable: {ex.Message}");
            }
        }
        if (artUnavailable)
        {
            if (ShowingScan)
            {
                Fill(b, ScanRect(348, 14, 304, 406), new Color(243, 194, 133));
                return;
            }
            DrawButton(b, netEaseChoice, T("provider.netease-login"), true, providerFocus == MusicProvider.NetEase);
            DrawButton(b, qqChoice, T("provider.qq-login"), true, providerFocus == MusicProvider.QqMusic);
            DrawButton(b, kuGouChoice, T("provider.kugou-login"), true, providerFocus == MusicProvider.KuGouLite);
        }
    }

    private static string ProviderLabel(MusicProvider provider) => provider switch
    {
        MusicProvider.QqMusic => "provider.qq",
        MusicProvider.KuGouLite => "provider.kugou",
        _ => "provider.netease"
    };
}
