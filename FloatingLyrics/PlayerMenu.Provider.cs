using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private readonly MusicService netEase;
    private readonly MusicService qqMusic;
    private readonly Action<MusicProvider> saveProvider;
    private bool choosingProvider;
    private MusicProvider providerFocus;
    private bool showProviderFocus;
    private Rectangle providerBrand;
    private Rectangle providerTitle;
    private Rectangle providerHint;
    private Rectangle netEaseChoice;
    private Rectangle qqChoice;

    private MusicService ActiveService => config.Provider == MusicProvider.QqMusic ? qqMusic : netEase;
    private IMusicAccount account => ActiveService.Account;
    private IMusicCatalog catalog => ActiveService.Catalog;
    private bool SignedIn => config.Provider != MusicProvider.None && account.Profile is not null;

    private void OpenProviderPicker()
    {
        CloseAccountPanel();
        ReleaseSearchFocus();
        dragPosition = null;
        queueOpen = false;
        CloseSettings();
        choosingProvider = true;
        providerFocus = config.Provider == MusicProvider.QqMusic ? MusicProvider.QqMusic : MusicProvider.NetEase;
        showProviderFocus = false;
        Layout();
    }

    private void CloseProviderPicker()
    {
        choosingProvider = false;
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
            OpenAccountPanel();
        else
            Layout();
    }

    private void ClickProvider(int x, int y)
    {
        if (netEaseChoice.Contains(x, y))
            ChooseProvider(MusicProvider.NetEase);
        else if (qqChoice.Contains(x, y))
            ChooseProvider(MusicProvider.QqMusic);
    }

    private void HandleProviderKey(Keys key)
    {
        switch (key)
        {
            case Keys.Up or Keys.Left: providerFocus = MusicProvider.NetEase; showProviderFocus = true; break;
            case Keys.Down or Keys.Right: providerFocus = MusicProvider.QqMusic; showProviderFocus = true; break;
            case Keys.Tab:
                providerFocus = providerFocus == MusicProvider.NetEase ? MusicProvider.QqMusic : MusicProvider.NetEase;
                showProviderFocus = true;
                break;
            case Keys.Enter: ChooseProvider(providerFocus); break;
            case Keys.Escape: CloseProviderPicker(); break;
        }
    }

    private void LayoutProviders()
    {
        providerBrand = new Rectangle(panel.X + 16, panel.Y + 10, Math.Min(220, settingsButton.X - panel.X - 20), 40);
        bool sideBySide = panel.Width >= 565;
        const int gap = 12;
        int cardWidth = Math.Min(280, (panel.Width - 36 - (sideBySide ? gap : 0)) / (sideBySide ? 2 : 1));
        int cardHeight = panel.Height >= 380 ? 80 : 64;
        int groupHeight = 92 + (sideBySide ? cardHeight : cardHeight * 2 + gap);
        int top = panel.Y + Math.Max(58, (panel.Height - groupHeight) / 2 + 10);
        providerTitle = new Rectangle(panel.X + 14, top, panel.Width - 28, 44);
        providerHint = new Rectangle(providerTitle.X, providerTitle.Bottom + 2, providerTitle.Width, 27);
        int left = panel.Center.X - (sideBySide ? cardWidth * 2 + gap : cardWidth) / 2;
        netEaseChoice = new Rectangle(left, providerHint.Bottom + 16, cardWidth, cardHeight);
        qqChoice = sideBySide ? new Rectangle(netEaseChoice.Right + gap, netEaseChoice.Y, cardWidth, cardHeight) :
            new Rectangle(left, netEaseChoice.Bottom + gap, cardWidth, cardHeight);
    }

    private void DrawProviders(SpriteBatch b)
    {
        DrawBrand(b, providerBrand, T("menu.title"), MenuIcon.Music);
        DrawLabel(b, T("provider.title"), providerTitle, Ink, 1.38f, centered: true);
        DrawLabel(b, T("provider.hint"), providerHint, MutedInk, 0.93f, centered: true);
        DrawProviderCard(b, netEaseChoice, MusicProvider.NetEase);
        DrawProviderCard(b, qqChoice, MusicProvider.QqMusic);
    }

    private void DrawProviderCard(SpriteBatch b, Rectangle card, MusicProvider provider)
    {
        bool hovered = card.Contains(hover);
        bool focused = showProviderFocus && provider == providerFocus;
        FillRounded(b, card, hovered || focused ? Accent : Line, 12);
        Rectangle inside = card;
        int border = focused ? 2 : 1;
        inside.Inflate(-border, -border);
        FillRounded(b, inside, hovered ? HoverBackground : Surface, 11);
        var mark = new Rectangle(card.X + 14, card.Center.Y - 19, 38, 38);
        FillRounded(b, mark, PlayingBackground, 10);
        DrawMenuIcon(b, ProviderIcon(provider), mark.Center, AccentHover);
        var name = new Rectangle(mark.Right + 12, card.Center.Y - 22, card.Right - mark.Right - 42, 25);
        DrawLabel(b, T(ProviderLabel(provider)), name, Ink, 1.07f);
        var hint = new Rectangle(name.X, name.Bottom, name.Width, 19);
        DrawLabel(b, T(provider == MusicProvider.QqMusic ? "provider.qq-scan" : "provider.netease-scan"), hint, MutedInk, 0.78f);
        DrawMenuIcon(b, MenuIcon.Chevron, new Point(card.Right - 18, card.Center.Y), AccentHover);
    }

    private static string ProviderLabel(MusicProvider provider) =>
        provider == MusicProvider.QqMusic ? "provider.qq" : "provider.netease";
}
