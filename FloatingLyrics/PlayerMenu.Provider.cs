using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private readonly IReadOnlyDictionary<MusicProvider, MusicService> services;
    private static readonly MusicProvider[] ProviderOrder = { MusicProvider.NetEase, MusicProvider.QqMusic, MusicProvider.KuGouLite };
    private static readonly MusicProvider[] SecondPageProviders = { MusicProvider.Local, MusicProvider.Follow, MusicProvider.KuGouMusic };
    private MusicProvider[] VisibleProviders => secondPage ? SecondPageProviders : ProviderOrder;
    private bool secondPage;
    private const float SlideSeconds = .68f;
    private float slide;
    private float SlideTarget => secondPage ? 1 : 0;
    private bool Sliding => slide != SlideTarget;
    private Rectangle pageChoice, localChoice, kuGouMusicChoice, followChoice;
    private float pageLift, localLift, kuGouMusicLift, followLift;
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

    // The same board follows the player from the tree through sign-in to the garden.
    private (Rectangle Board, string Track, float Lift, int Bob) ProviderSign(MusicProvider provider) => provider switch
    {
        MusicProvider.NetEase => (netEaseChoice, "netease", netEaseLift, 0),
        MusicProvider.QqMusic => (qqChoice, "qq", qqLift, 1),
        MusicProvider.KuGouLite => (kuGouChoice, "kugou", kuGouLift, 2),
        MusicProvider.Local => (localChoice, "local", localLift, 0),
        MusicProvider.Follow => (followChoice, "follow", followLift, 1),
        MusicProvider.KuGouMusic => (kuGouMusicChoice, "kugou-music", kuGouMusicLift, 2),
        _ => throw new ArgumentOutOfRangeException(nameof(provider))
    };

    private MusicService ActiveService => services[config.Provider];
    private IMusicAccount account => ActiveService.Account ?? throw new InvalidOperationException("Local playlists have no account.");
    private IMusicCatalog catalog => ActiveService.Catalog;
    private bool IsFollowing => config.Provider == MusicProvider.Follow;
    private bool CanStream => !IsFollowing && config.Provider != MusicProvider.None && catalog is IPlayableMusicCatalog;
    private bool IsLocal => config.Provider == MusicProvider.Local;
    private LocalMusicCatalog LocalLibrary => (LocalMusicCatalog)catalog;
    private bool SignedIn => IsFollowing || config.Provider != MusicProvider.None &&
        (IsLocal ? !accountOpen && LocalLibrary.HasPlaylists : account.Profile is not null);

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
            netEaseLift = qqLift = kuGouLift = localLift = kuGouMusicLift = followLift = pageLift = 0;
        }
        providerSeen = true;
        secondPage = SecondPageProviders.Contains(config.Provider);
        slide = SlideTarget;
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
            if (IsFollowing)
            {
                playback.SelectFollow();
                ResetLibrary();
            }
            else
                ClearAccountLibrary();
        }

        SelectPage(PlayerPage.Home);
        if (IsLocal || !SignedIn)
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
        if (Sliding)
        {
            slide = SlideTarget;
            return;
        }
        if (ProviderAt(new Point(x, y)) is { } choice)
            ActivateSign(choice);
    }

    // None is the page-turn sign. A null hit is empty space.
    private MusicProvider? ProviderAt(Point p)
    {
        if (Sliding || ReturningToMaple)
            return null;
        // Undo the displayed tilt for both hover and clicks, including mid-turn.
        Vector2 local = Vector2.Transform(new Vector2(p.X, p.Y), MapleRotation(-mapleTurn));
        var point = new Point((int)MathF.Round(local.X), (int)MathF.Round(local.Y));
        if (SignHit(pageChoice, point))
            return MusicProvider.None;
        foreach (MusicProvider provider in VisibleProviders)
        {
            if (SignHit(ProviderSign(provider).Board, point))
                return provider;
        }
        return null;
    }

    private void ActivateSign(MusicProvider choice)
    {
        if (choice != MusicProvider.None)
        {
            ChooseProvider(choice);
            return;
        }
        secondPage = !secondPage;
        providerFocus = VisibleProviders[0];
        if (artUnavailable)
            slide = SlideTarget;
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
        if (Sliding && key is Keys.Enter or Keys.Space)
        {
            slide = SlideTarget;
            return;
        }
        if (key is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Tab or Keys.PageDown or Keys.PageUp)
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
                MusicProvider[] choices = VisibleProviders;
                int index = providerFocus == MusicProvider.None ? choices.Length : Array.IndexOf(choices, providerFocus);
                int next = (index + step + choices.Length + 1) % (choices.Length + 1);
                providerFocus = next == choices.Length ? MusicProvider.None : choices[next];
                showProviderFocus = true;
                break;
            case Keys.PageDown when !secondPage:
            case Keys.PageUp when secondPage:
                showProviderFocus = true;
                ActivateSign(MusicProvider.None);
                break;
            case Keys.Enter: ActivateSign(providerFocus); break;
            case Keys.Escape when secondPage: ActivateSign(MusicProvider.None); break;
            case Keys.Escape: CloseProviderPicker(); break;
        }
    }

    private void AdvanceProviderScene(GameTime time)
    {
        double dt = time.ElapsedGameTime.TotalSeconds;
        if (ReturningToMaple)
            scanTime = Math.Max(0, scanTime - dt);
        providerTime += dt;
        float step = (float)dt / SlideSeconds;
        slide = secondPage ? Math.Min(1, slide + step) : Math.Max(0, slide - step);
        AdvanceMapleTurn((float)dt);
        float blend = 1f - MathF.Exp(-18 * (float)dt);
        MusicProvider? focus = providerTime < SignEnd || Sliding ? null :
            showProviderFocus ? providerFocus : ProviderAt(hover);
        netEaseLift += ((focus == MusicProvider.NetEase ? 1f : 0f) - netEaseLift) * blend;
        qqLift += ((focus == MusicProvider.QqMusic ? 1f : 0f) - qqLift) * blend;
        kuGouLift += ((focus == MusicProvider.KuGouLite ? 1f : 0f) - kuGouLift) * blend;
        localLift += ((focus == MusicProvider.Local ? 1f : 0f) - localLift) * blend;
        kuGouMusicLift += ((focus == MusicProvider.KuGouMusic ? 1f : 0f) - kuGouMusicLift) * blend;
        followLift += ((focus == MusicProvider.Follow ? 1f : 0f) - followLift) * blend;
        pageLift += ((focus == MusicProvider.None ? 1f : 0f) - pageLift) * blend;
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
        int pageWidth = Math.Max(92, boardWidth * 3 / 4);
        int pageHeight = Math.Max(28, boardHeight * 4 / 5);
        int pageGap = Math.Max(52, boardHeight + 15);
        int available = Game1.uiViewport.Height - 22 - pageGap;

        // Nest the upper sign between the lower two. In tight windows the lower
        // row can sit below the roots instead of obscuring the base of the tree.
        bool narrow = panel.Width < 440 || panel.Height < 316;
        treeHeight = Math.Min(treeHeight, Math.Max(1, Math.Min(
            (int)((available - boardHeight) / (narrow ? .99 : .85)), (int)((available - boardHeight - rowGap) / .735))));
        treeWidth = (int)Math.Round(treeHeight * (1000d / 450));
        int upper = (int)Math.Round(treeHeight * (boardWidth > treeWidth * .15 ? .735 : .714));
        int lowerLeft = Math.Max(upper + rowGap, (int)(treeHeight * (narrow ? .99 : .85)));
        int lowerRight = Math.Max(upper + rowGap, (int)(treeHeight * (narrow ? .99 : .844)));
        int y = panel.Center.Y - Math.Max(treeHeight, lowerLeft + boardHeight) / 2;
        y = Math.Min(y, Game1.uiViewport.Height - 12 - lowerLeft - boardHeight - pageGap);
        int spread = Math.Max((int)Math.Round(treeWidth * .098), boardWidth / 2 + 9);
        int offset = (int)Math.Round(treeWidth * .176);
        int middle = Math.Min(panel.Center.X + treeWidth * 15 / 100, panel.Right - 6 - boardWidth / 2 - spread);
        mapleBounds = new Rectangle(middle - offset - treeWidth / 2, y, treeWidth, treeHeight);
        Rectangle Place(int x, int top) => new(x - boardWidth / 2, y + top, boardWidth, boardHeight);
        netEaseChoice = Place(middle - spread, lowerLeft);
        qqChoice = Place(middle, upper);
        kuGouChoice = Place(middle + spread, lowerRight);
        localChoice = netEaseChoice;
        followChoice = qqChoice;
        kuGouMusicChoice = kuGouChoice;
        pageChoice = new Rectangle(middle - pageWidth / 2, y + lowerLeft + (boardHeight - pageHeight) / 2 + pageGap,
            pageWidth, pageHeight);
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
            foreach (MusicProvider provider in VisibleProviders)
            {
                var sign = ProviderSign(provider);
                DrawButton(b, sign.Board, T(SignLabel(sign.Track, false)), true, providerFocus == provider);
            }
            DrawButton(b, pageChoice, T(secondPage ? "provider.previous" : "provider.next"), true, providerFocus == MusicProvider.None);
        }
    }

    internal static string ProviderLabel(MusicProvider provider) => provider switch
    {
        MusicProvider.QqMusic => "provider.qq",
        MusicProvider.KuGouLite => "provider.kugou",
        MusicProvider.KuGouMusic => "provider.kugou-music",
        MusicProvider.Follow => "provider.follow",
        MusicProvider.Local => "provider.local",
        _ => "provider.netease"
    };
}
