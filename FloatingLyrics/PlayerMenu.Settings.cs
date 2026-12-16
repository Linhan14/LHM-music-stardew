using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private enum SettingsGroup { Style, Particles, Cinematic, Shortcuts }

    private static readonly (string Title, string ShortTitle, MenuIcon Icon)[] SettingsGroups =
    {
        ("style.title", "settings.style", MenuIcon.Glow),
        ("nav.particles", "settings.particles", MenuIcon.Leaf),
        ("nav.cinematic", "settings.cinematic", MenuIcon.Cinematic),
        ("shortcuts.title", "settings.shortcuts", MenuIcon.Keyboard)
    };

    private readonly Rectangle[] groupTabs = new Rectangle[SettingsGroups.Length];
    private SettingsGroup settingsGroup;
    private bool compactSettings;
    private Rectangle settingsTitle;
    private Rectangle styleArea;
    private Rectangle particleArea;
    private Rectangle cinematicArea;
    private Rectangle shortcutArea;
    private int settingsRowHeight;

    private bool IsGroupVisible(SettingsGroup group) => !compactSettings || settingsGroup == group;

    private void OpenSettings(SettingsGroup group)
    {
        ReleaseSearchFocus();
        if (ShowSidebar && accountOpen)
            CloseAccountPanel();
        queueOpen = false;
        dragPosition = null;
        if (page != PlayerPage.Settings)
        {
            browsePage = page;
            page = PlayerPage.Settings;
            particleFocus = (int)config.ParticleStyle;
            cinematicFocus = CinematicControl.Mode;
            shortcutFocus = Shortcut.Player;
        }
        FocusSettingsGroup(group);
    }

    private void CloseSettings()
    {
        if (page != PlayerPage.Settings)
            return;

        CancelShortcutEdit();
        CloseColorPicker();
        EndParticlePreview();
        page = browsePage;
    }

    private void FocusSettingsGroup(SettingsGroup group)
    {
        if (group != SettingsGroup.Style)
            CloseColorPicker();
        if (group != SettingsGroup.Shortcuts)
            CancelShortcutEdit();
        if (group != SettingsGroup.Particles)
            EndParticlePreview();
        if (settingsGroup != group)
        {
            styleFocus = StyleControl.Glow;
            cinematicFocus = CinematicControl.Mode;
            particleFocus = (int)config.ParticleStyle;
            shortcutFocus = Shortcut.Player;
        }
        settingsGroup = group;
    }

    private void LayoutSettings()
    {
        settingsTitle = pageTitle;
        Rectangle body = pageBody;
        if (!ShowSidebar)
        {
            int pad = panel.Width >= 580 ? 24 : 12;
            settingsTitle = new Rectangle(panel.X + pad, close.Y, settingsButton.X - panel.X - pad - 8, close.Height);
            body = new Rectangle(panel.X + pad, panel.Y + 58, panel.Width - 2 * pad, panel.Height - 58 - pad);
        }

        // The same controls share one page, or one tab strip when two columns won't fit.
        compactSettings = body.Width < 680 || body.Height < 316;
        if (compactSettings)
        {
            int tabWidth = (settingsTitle.Width - 4 * (groupTabs.Length - 1)) / groupTabs.Length;
            for (int i = 0; i < groupTabs.Length; i++)
                groupTabs[i] = new Rectangle(settingsTitle.X + i * (tabWidth + 4), settingsTitle.Center.Y - 17, tabWidth, 34);
            styleArea = particleArea = cinematicArea = shortcutArea = body;
            settingsRowHeight = Math.Clamp((body.Height - 36) / 3, 20, 38);
        }
        else
        {
            const int columnGap = 36;
            const int sectionGap = 20;
            int columnWidth = (body.Width - columnGap) / 2;
            int right = body.Right - columnWidth;
            int halfHeight = (body.Height - sectionGap) / 2;
            settingsRowHeight = Math.Min(38, (halfHeight - 36) / 3);
            int particleHeight = 2 * settingsRowHeight + 30;
            styleArea = new Rectangle(body.X, body.Y, columnWidth, body.Height - particleHeight - sectionGap);
            particleArea = new Rectangle(body.X, body.Bottom - particleHeight, columnWidth, particleHeight);
            cinematicArea = new Rectangle(right, body.Y, columnWidth, halfHeight);
            shortcutArea = new Rectangle(right, body.Bottom - halfHeight, columnWidth, halfHeight);
        }

        FinishColorDrag();
        LayoutStyle();
        LayoutParticles();
        LayoutSettingRows(cinematicArea, out cinematicAction, out cinematicShortcut, out cinematicEntrySetting, out cutsceneLyricsSetting);
        LayoutSettingRows(shortcutArea, out resetShortcuts, out shortcutHint, out playerShortcutRow, out cinematicShortcutRow);
    }

    private void LayoutSettingRows(Rectangle area, out Rectangle action, out Rectangle hint, out Rectangle first, out Rectangle second)
    {
        int width = Math.Min(156, area.Width);
        int x = compactSettings ? area.X : area.Right - width;
        action = new Rectangle(x, area.Y, width, settingsRowHeight);
        hint = new Rectangle(area.X, action.Bottom + 2, area.Width, 24);
        first = new Rectangle(area.X, hint.Bottom + 4, area.Width, settingsRowHeight);
        second = new Rectangle(area.X, first.Bottom + 6, area.Width, settingsRowHeight);
    }

    private void ClickSettings(int x, int y)
    {
        if (compactSettings)
        {
            for (int i = 0; i < groupTabs.Length; i++)
            {
                if (!groupTabs[i].Contains(x, y))
                    continue;
                FocusSettingsGroup((SettingsGroup)i);
                return;
            }
        }

        if (IsGroupVisible(SettingsGroup.Style) && styleArea.Contains(x, y))
        {
            FocusSettingsGroup(SettingsGroup.Style);
            ClickStyle(x, y);
        }
        else if (IsGroupVisible(SettingsGroup.Particles) && particleArea.Contains(x, y))
        {
            FocusSettingsGroup(SettingsGroup.Particles);
            ClickParticles(x, y);
        }
        else if (IsGroupVisible(SettingsGroup.Cinematic) && cinematicArea.Contains(x, y))
        {
            FocusSettingsGroup(SettingsGroup.Cinematic);
            if (cinematicAction.Contains(x, y))
                ActivateCinematicControl(CinematicControl.Mode);
            else if (cinematicEntrySetting.Contains(x, y))
                ActivateCinematicControl(CinematicControl.EntryAnimation);
            else if (cutsceneLyricsSetting.Contains(x, y))
                ActivateCinematicControl(CinematicControl.CutsceneLyrics);
        }
        else if (IsGroupVisible(SettingsGroup.Shortcuts) && shortcutArea.Contains(x, y))
        {
            FocusSettingsGroup(SettingsGroup.Shortcuts);
            ClickShortcuts(x, y);
        }
    }

    private bool HandleSettingsKey(Keys key)
    {
        if (editingColor.HasValue)
        {
            HandleColorKey(key);
            return true;
        }
        if (editingShortcut.HasValue)
        {
            if (key == Keys.Escape)
                CancelShortcutEdit();
            return true;
        }
        if (key == Keys.Escape)
        {
            CloseSettings();
            return true;
        }
        if (key is Keys.G or Keys.P)
        {
            SettingsGroup group = key == Keys.G ? SettingsGroup.Style : SettingsGroup.Particles;
            if (settingsGroup == group)
                CloseSettings();
            else
                FocusSettingsGroup(group);
            return true;
        }
        if (key == Keys.Tab)
        {
            if (settingsGroup == SettingsGroup.Cinematic && cinematicFocus != CinematicControl.CutsceneLyrics)
                cinematicFocus++;
            else if (settingsGroup == SettingsGroup.Shortcuts && shortcutFocus == Shortcut.Player)
                shortcutFocus = Shortcut.Cinematic;
            else
                FocusSettingsGroup((SettingsGroup)(((int)settingsGroup + 1) % SettingsGroups.Length));
            return true;
        }
        if (settingsGroup == SettingsGroup.Style)
            return HandleStyleKey(key);
        if (settingsGroup == SettingsGroup.Particles)
            return HandleParticleKey(key);
        if (key != Keys.Enter)
            return false;
        if (settingsGroup == SettingsGroup.Cinematic)
            ActivateCinematicControl(cinematicFocus);
        else
            BeginShortcutEdit(shortcutFocus);
        return true;
    }

    private void DrawSettings(SpriteBatch b)
    {
        if (compactSettings)
        {
            for (int i = 0; i < groupTabs.Length; i++)
            {
                var tab = groupTabs[i];
                var group = SettingsGroups[i];
                bool active = settingsGroup == (SettingsGroup)i;
                string title = T(group.ShortTitle);
                bool iconOnly = tab.Width < (title.Length <= 2 ? 40 : 58);
                DrawSettingChoice(b, tab, iconOnly ? string.Empty : title, active);
                if (iconOnly)
                    DrawMenuIcon(b, group.Icon, tab.Center, active ? AccentHover : MutedInk);
            }
        }
        else
        {
            DrawLabel(b, T("nav.settings"), settingsTitle, Ink, 1.18f);
            Fill(b, new Rectangle((styleArea.Right + cinematicArea.Left) / 2, styleArea.Top, 1, particleArea.Bottom - styleArea.Top), RowLine);
            Fill(b, new Rectangle(styleArea.X, styleArea.Bottom + 10, styleArea.Width, 1), RowLine);
            Fill(b, new Rectangle(cinematicArea.X, cinematicArea.Bottom + 10, cinematicArea.Width, 1), RowLine);
            DrawGroupTitle(b, SettingsGroup.Particles, particleArea, particlePreviewButton);
            DrawGroupTitle(b, SettingsGroup.Cinematic, cinematicArea, cinematicAction);
            DrawGroupTitle(b, SettingsGroup.Shortcuts, shortcutArea, resetShortcuts);
        }

        if (IsGroupVisible(SettingsGroup.Style) || IsGroupVisible(SettingsGroup.Particles))
            DrawSettingsSample(b, previewSeason);
        if (IsGroupVisible(SettingsGroup.Style))
            DrawStyle(b);
        if (IsGroupVisible(SettingsGroup.Particles))
            DrawParticles(b);
        if (IsGroupVisible(SettingsGroup.Cinematic))
            DrawCinematicSettings(b);
        if (IsGroupVisible(SettingsGroup.Shortcuts))
            DrawShortcuts(b);
    }

    private void DrawGroupTitle(SpriteBatch b, SettingsGroup group, Rectangle area, Rectangle control)
    {
        var (title, _, icon) = SettingsGroups[(int)group];
        Color color = group == settingsGroup ? AccentHover : Ink;
        DrawMenuIcon(b, icon, new Point(area.X + 10, control.Center.Y), color);
        DrawLabel(b, T(title), new Rectangle(area.X + 28, control.Y, control.X - area.X - 32, control.Height), color, 0.94f, shrinkToFit: true);
    }
}
