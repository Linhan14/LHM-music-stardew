using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private enum SettingsGroup { Style, Lyrics, Particles, Idle, Cinematic, Shortcuts }

    private static readonly (string Title, string ShortTitle, MenuIcon Icon)[] SettingsGroups =
    {
        ("style.title", "settings.style", MenuIcon.Glow),
        ("lyrics.title", "settings.lyrics", MenuIcon.Music),
        ("nav.particles", "settings.particles", MenuIcon.Leaf),
        ("idle.title", "idle.tab", MenuIcon.Clock),
        ("nav.cinematic", "settings.cinematic", MenuIcon.Cinematic),
        ("shortcuts.title", "settings.shortcuts", MenuIcon.Keyboard)
    };

    private const int SettingsRowHeight = 36;
    private const int SettingsRowStep = 48;
    private const int SettingsHeaderHeight = 44;
    private const int SectionGap = 24;
    private readonly Rectangle[] sectionLinks = new Rectangle[SettingsGroups.Length];
    private readonly RasterizerState settingsClip = new() { ScissorTestEnable = true };
    private SettingsGroup settingsGroup = SettingsGroup.Style;
    private Rectangle settingsTitle, settingsView, settingsTrack, settingsThumb, settingsScrollRegion;
    private Rectangle styleArea, lyricsArea, particleArea, cinematicArea, shortcutArea;
    private int settingsScroll, settingsTarget, settingsMaxScroll;
    private int? scrollGrab;

    private void OpenSettings(SettingsGroup? group = null)
    {
        ReleaseSearchFocus();
        if (ShowSidebar && accountOpen)
            CloseAccountPanel();
        queueOpen = false;
        dragPosition = null;
        if (page != PlayerPage.Settings)
        {
            bool fromScan = ShowingScan;
            browsePage = page;
            page = PlayerPage.Settings;
            if (fromScan)
                Layout();
            lyricFocus = LyricControl.KeepLevel;
            particleFocus = (int)config.ParticleStyle;
            cinematicFocus = CinematicControl.Mode;
            shortcutFocus = Shortcut.Player;
            idleFocus = IdleControl.Enabled;
            JumpToGroup(group ?? SettingsGroup.Style);
        }
        else if (group.HasValue)
            JumpToGroup(group.Value);
    }

    private void CloseSettings()
    {
        if (page != PlayerPage.Settings)
            return;

        FinishDelay();
        CancelShortcutEdit();
        CloseColorPicker();
        EndParticlePreview();
        scrollGrab = null;
        page = browsePage;
        if (ShowingScan)
            Layout();
    }

    private void FocusSettingsGroup(SettingsGroup group)
    {
        if (group != SettingsGroup.Idle)
            FinishDelay();
        if (group != SettingsGroup.Style)
            CloseColorPicker(keepFollowingRows: true);
        if (group != SettingsGroup.Shortcuts)
            CancelShortcutEdit();
        if (group != SettingsGroup.Particles)
            EndParticlePreview();
        if (settingsGroup != group)
        {
            styleFocus = StyleControl.Glow;
            lyricFocus = LyricControl.KeepLevel;
            cinematicFocus = CinematicControl.Mode;
            particleFocus = (int)config.ParticleStyle;
            shortcutFocus = Shortcut.Player;
            idleFocus = IdleControl.Enabled;
        }
        settingsGroup = group;
    }

    private Rectangle GroupArea(SettingsGroup group) => group switch
    {
        SettingsGroup.Style => styleArea,
        SettingsGroup.Lyrics => lyricsArea,
        SettingsGroup.Particles => particleArea,
        SettingsGroup.Idle => idleArea,
        SettingsGroup.Cinematic => cinematicArea,
        _ => shortcutArea
    };

    private void LayoutSettings()
    {
        FinishColorDrag();
        scrollGrab = null;
        settingsTitle = pageTitle;
        Rectangle body = pageBody;
        if (!ShowSidebar)
        {
            int pad = panel.Width >= 580 ? 24 : 12;
            settingsTitle = new Rectangle(panel.X + pad, close.Y, settingsButton.X - panel.X - pad - 8, close.Height);
            body = new Rectangle(panel.X + pad, panel.Y + 58, panel.Width - 2 * pad, panel.Height - 58 - pad);
        }

        // Header links are anchors in the same scrollable list. Keep the footer and sidebar outside it.
        int linkWidth = Math.Min(85, (settingsTitle.Width - 92) / sectionLinks.Length);
        for (int i = 0; i < sectionLinks.Length; i++)
            sectionLinks[i] = linkWidth < 55 ? Rectangle.Empty : new Rectangle(
                settingsTitle.Right - (sectionLinks.Length - i) * linkWidth, settingsTitle.Y, linkWidth, settingsTitle.Height);
        if (!sectionLinks[0].IsEmpty)
            settingsTitle.Width = sectionLinks[0].Left - settingsTitle.Left - 8;

        settingsScrollRegion = Rectangle.Union(settingsTitle, body);
        settingsTrack = new Rectangle(body.Right - 14, body.Y, 16, body.Height);
        settingsView = new Rectangle(body.X, body.Y, Math.Max(1, body.Width - 26), body.Height);
        settingsTarget = settingsScroll;
        PositionSettings();
    }

    private void PositionSettings()
    {
        int width = settingsView.Width;
        int styleRows = editingColor.HasValue ? ColorPickerRowCount : StyleRowCount;
        int styleHeight = SettingsHeaderHeight + 12 + 80 + 12 + styleRows * SettingsRowStep;
        const int lyricsHeight = SettingsHeaderHeight + LyricRowCount * SettingsRowStep + 40;
        int particleHeight = SettingsHeaderHeight + 12 + ParticleControlsHeight(width) + 12 + 92 + 12;
        const int idleHeight = SettingsHeaderHeight + IdleControlCount * SettingsRowStep + 2 * IdleHintHeight + 42;
        const int cinemaHeight = SettingsHeaderHeight + 12 + 24 + 8 + SettingsRowHeight + 12;
        const int keyHeight = cinemaHeight + SettingsRowStep;
        int length = styleHeight + lyricsHeight + particleHeight + idleHeight + cinemaHeight + keyHeight
            + (SettingsGroups.Length - 1) * SectionGap + 16;
        settingsMaxScroll = Math.Max(0, length - settingsView.Height);
        settingsScroll = Math.Clamp(settingsScroll, 0, settingsMaxScroll);
        settingsTarget = Math.Clamp(settingsTarget, 0, settingsMaxScroll);

        int y = settingsView.Top + 6 - settingsScroll;
        Rectangle Section(int height)
        {
            var area = new Rectangle(settingsView.X, y, width, height);
            y += height + SectionGap;
            return area;
        }
        styleArea = Section(styleHeight);
        lyricsArea = Section(lyricsHeight);
        particleArea = Section(particleHeight);
        idleArea = Section(idleHeight);
        cinematicArea = Section(cinemaHeight);
        shortcutArea = Section(keyHeight);
        LayoutStyle();
        LayoutParticles();
        LayoutIdleSettings();
        LayoutSettingRows(cinematicArea, out cinematicAction, out cinematicShortcut, out cinematicEntrySetting);
        LayoutSettingRows(shortcutArea, out resetShortcuts, out shortcutHint, out playerShortcutRow);
        cinematicShortcutRow = playerShortcutRow;
        cinematicShortcutRow.Offset(0, SettingsRowStep);

        int thumb = Math.Min(settingsTrack.Height, Math.Max(28, settingsTrack.Height * settingsView.Height / length));
        int travel = settingsTrack.Height - thumb;
        settingsThumb = new Rectangle(settingsTrack.X,
            settingsTrack.Y + (int)MathF.Round(travel * settingsScroll / (float)Math.Max(1, settingsMaxScroll)),
            settingsTrack.Width, thumb);
    }

    private static Rectangle SettingsRows(Rectangle area)
    {
        int pad = area.Width >= 400 ? 16 : 10;
        return new Rectangle(area.X + pad, area.Y + SettingsHeaderHeight + 12,
            area.Width - 2 * pad, area.Height - SettingsHeaderHeight - 24);
    }

    private static Rectangle SettingsAction(Rectangle area, int width = 162)
    {
        width = Math.Min(width, area.Width / 2);
        return new Rectangle(area.Right - width, area.Top, width, SettingsRowHeight);
    }

    private static void LayoutSettingRows(Rectangle area, out Rectangle action, out Rectangle hint, out Rectangle first)
    {
        Rectangle rows = SettingsRows(area);
        action = SettingsAction(area);
        hint = new Rectangle(rows.X, rows.Y, rows.Width, 24);
        first = new Rectangle(rows.X, hint.Bottom + 8, rows.Width, SettingsRowHeight);
    }

    private void JumpToGroup(SettingsGroup group)
    {
        FocusSettingsGroup(group);
        SetSettingsScroll(settingsScroll + GroupArea(group).Top - settingsView.Top - 6);
    }

    private void SetSettingsScroll(int offset)
    {
        settingsScroll = settingsTarget = offset;
        PositionSettings();
    }

    private void ScrollSettings(int delta)
    {
        if (scrollGrab.HasValue || draggingColor)
            return;
        FinishDelay();
        FinishColorInput();
        CancelShortcutEdit();
        settingsTarget = Math.Clamp(settingsTarget + delta, 0, settingsMaxScroll);
    }

    private void AdvanceSettingsScroll(GameTime time)
    {
        int distance = settingsTarget - settingsScroll;
        if (distance == 0 || page != PlayerPage.Settings || scrollGrab.HasValue)
            return;
        float fraction = 1 - MathF.Exp(-(float)time.ElapsedGameTime.TotalMilliseconds / 60);
        settingsScroll += Math.Sign(distance) * Math.Max(1, (int)MathF.Ceiling(Math.Abs(distance) * fraction));
        PositionSettings();
    }

    private void DragSettingsScroll(int y)
    {
        int travel = settingsTrack.Height - settingsThumb.Height;
        if (scrollGrab is not { } grab || travel <= 0 || y - grab == settingsThumb.Top)
            return;
        float fraction = Math.Clamp((y - grab - settingsTrack.Top) / (float)travel, 0, 1);
        SetSettingsScroll((int)MathF.Round(fraction * settingsMaxScroll));
    }

    private void RevealSetting(Rectangle control)
    {
        settingsTarget = settingsScroll;
        int top = settingsView.Top + 4;
        int bottom = settingsView.Bottom - 4;
        if (control.Top < top)
            SetSettingsScroll(settingsScroll + control.Top - top);
        else if (control.Bottom > bottom)
            SetSettingsScroll(settingsScroll + control.Bottom - bottom);
    }

    private SettingsGroup VisibleSettingsGroup()
    {
        if (settingsScroll == settingsMaxScroll)
            return SettingsGroup.Shortcuts;
        int y = settingsView.Top + settingsView.Height / 4;
        for (int i = SettingsGroups.Length - 1; i > 0; i--)
        {
            if (GroupArea((SettingsGroup)i).Top <= y)
                return (SettingsGroup)i;
        }
        return SettingsGroup.Style;
    }

    private Rectangle FocusedSetting()
    {
        return settingsGroup switch
        {
            SettingsGroup.Style when editingColor.HasValue => colorSliders[colorChannel],
            SettingsGroup.Style => styleFocus switch
            {
                StyleControl.FontSize => fontSizeRow,
                StyleControl.OutlineWidth => outlineRow,
                StyleControl.Glow => glowLabel,
                _ => colorButtons[styleFocus - StyleControl.TextColor]
            },
            SettingsGroup.Lyrics => LyricRow(lyricFocus),
            SettingsGroup.Particles => particleChoices[particleFocus],
            SettingsGroup.Idle => idleFocus switch
            {
                IdleControl.Enabled => idleToggle,
                IdleControl.PauseTime => idlePauseTime,
                IdleControl.Delay => delayValue,
                _ => playerLeft
            },
            SettingsGroup.Cinematic => cinematicFocus == CinematicControl.Mode ? cinematicAction : cinematicEntrySetting,
            _ => shortcutFocus == Shortcut.Player ? playerShortcutRow : cinematicShortcutRow
        };
    }

    private void RevealFocus()
    {
        Rectangle area = GroupArea(settingsGroup);
        Rectangle focus = FocusedSetting();
        if (settingsGroup == SettingsGroup.Idle && idleFocus is IdleControl.Enabled or IdleControl.PauseTime &&
            focus.Height + IdleHintHeight <= settingsView.Height - 8)
            focus.Height += IdleHintHeight;
        RevealSetting(area.Height <= settingsView.Height - 8 ? area : focus);
    }

    private void ClickSettings(int x, int y)
    {
        settingsTarget = settingsScroll;
        for (int i = 0; i < sectionLinks.Length; i++)
        {
            if (sectionLinks[i].Contains(x, y))
            {
                JumpToGroup((SettingsGroup)i);
                return;
            }
        }
        if (settingsMaxScroll > 0 && settingsTrack.Contains(x, y))
        {
            if (settingsThumb.Contains(x, y))
                scrollGrab = y - settingsThumb.Y;
            else
            {
                scrollGrab = settingsThumb.Height / 2;
                DragSettingsScroll(y);
            }
            return;
        }
        if (!settingsView.Contains(x, y))
            return;
        if (styleArea.Contains(x, y))
        {
            FocusSettingsGroup(SettingsGroup.Style);
            ClickStyle(x, y);
        }
        else if (lyricsArea.Contains(x, y))
        {
            FocusSettingsGroup(SettingsGroup.Lyrics);
            ClickLyricSettings(x, y);
        }
        else if (particleArea.Contains(x, y))
        {
            FocusSettingsGroup(SettingsGroup.Particles);
            ClickParticles(x, y);
        }
        else if (cinematicArea.Contains(x, y))
        {
            FocusSettingsGroup(SettingsGroup.Cinematic);
            if (cinematicAction.Contains(x, y))
                ActivateCinematicControl(CinematicControl.Mode);
            else if (cinematicEntrySetting.Contains(x, y))
                ActivateCinematicControl(CinematicControl.EntryAnimation);
        }
        else if (shortcutArea.Contains(x, y))
        {
            FocusSettingsGroup(SettingsGroup.Shortcuts);
            ClickShortcuts(x, y);
        }
        else if (idleArea.Contains(x, y))
        {
            FocusSettingsGroup(SettingsGroup.Idle);
            ClickIdleSettings(x, y);
        }
    }

    private bool HandleSettingsKey(Keys key)
    {
        if (delayInput is not null || scrollGrab.HasValue)
            return true;
        if (editingShortcut.HasValue)
        {
            if (key == Keys.Escape)
                CancelShortcutEdit();
            return true;
        }
        if (key is Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End)
        {
            int pageStep = Math.Max(48, settingsView.Height - 50);
            ScrollSettings(key switch
            {
                Keys.Home => -settingsMaxScroll,
                Keys.End => settingsMaxScroll,
                Keys.PageUp => -pageStep,
                _ => pageStep
            });
            return true;
        }
        // After a mouse scroll the keyboard focus may be off screen. Reveal it before changing a value.
        if ((key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Enter or Keys.Tab ||
             (key == Keys.Space && settingsGroup is SettingsGroup.Idle or SettingsGroup.Lyrics)) &&
            !settingsView.Contains(FocusedSetting().Center))
        {
            FocusSettingsGroup(VisibleSettingsGroup());
            RevealFocus();
            return true;
        }
        if (editingColor.HasValue)
        {
            HandleColorKey(key);
            RevealFocus();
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
            if (settingsGroup == group && settingsView.Contains(GroupArea(group).Location))
                CloseSettings();
            else
                JumpToGroup(group);
            return true;
        }
        if (key == Keys.Tab)
        {
            if (settingsGroup == SettingsGroup.Lyrics && lyricFocus != LyricControl.CutsceneMusic)
                lyricFocus++;
            else if (settingsGroup == SettingsGroup.Cinematic && cinematicFocus == CinematicControl.Mode)
                cinematicFocus = CinematicControl.EntryAnimation;
            else if (settingsGroup == SettingsGroup.Shortcuts && shortcutFocus == Shortcut.Player)
                shortcutFocus = Shortcut.Cinematic;
            else if (settingsGroup == SettingsGroup.Idle && idleFocus != IdleControl.Side)
                idleFocus++;
            else
                JumpToGroup((SettingsGroup)(((int)settingsGroup + 1) % SettingsGroups.Length));
            RevealFocus();
            return true;
        }
        bool handled;
        switch (settingsGroup)
        {
            case SettingsGroup.Idle:
                handled = HandleIdleKey(key);
                break;
            case SettingsGroup.Style:
                handled = HandleStyleKey(key);
                break;
            case SettingsGroup.Lyrics:
                handled = HandleLyricKey(key);
                break;
            case SettingsGroup.Particles:
                handled = HandleParticleKey(key);
                break;
            default:
                if (key != Keys.Enter)
                    return false;
                if (settingsGroup == SettingsGroup.Cinematic)
                    ActivateCinematicControl(cinematicFocus);
                else
                    BeginShortcutEdit(shortcutFocus);
                handled = true;
                break;
        }
        if (handled && page == PlayerPage.Settings)
            RevealFocus();
        return handled;
    }

    private void DrawSettings(SpriteBatch b)
    {
        DrawLabel(b, T("nav.settings"), settingsTitle, Ink, 1.18f, shrinkToFit: true);
        int current = (int)VisibleSettingsGroup();
        for (int i = 0; i < sectionLinks.Length; i++)
        {
            Rectangle link = sectionLinks[i];
            if (link.IsEmpty)
                continue;
            bool selected = i == current;
            Rectangle label = link;
            label.Inflate(-3, 0);
            DrawLabel(b, T(SettingsGroups[i].ShortTitle), label, selected || link.Contains(hover) ? AccentHover : MutedInk,
                0.83f, centered: true, shrinkToFit: true);
            if (selected)
                FillRounded(b, new Rectangle(link.Center.X - 15, link.Bottom - 3, 30, 3), Accent, 1);
        }
        Fill(b, new Rectangle(settingsView.X, settingsView.Top - 4, settingsView.Width, 1), RowLine);
        if (settingsMaxScroll > 0)
        {
            FillRounded(b, new Rectangle(settingsTrack.Center.X - 2, settingsTrack.Top, 4, settingsTrack.Height), RowLine, 2);
            bool active = scrollGrab.HasValue || settingsTrack.Contains(hover);
            int radius = active ? 4 : 3;
            FillRounded(b, new Rectangle(settingsTrack.Center.X - radius, settingsThumb.Top, radius * 2, settingsThumb.Height),
                active ? AccentHover : Accent * 0.72f, radius);
        }

        // Only the body scrolls. Restore the game's UI batch before drawing the queue, playback bar and cursor.
        GraphicsDevice device = b.GraphicsDevice;
        b.End();
        Rectangle previous = device.ScissorRectangle;
        device.ScissorRectangle = Rectangle.Intersect(device.Viewport.Bounds, settingsView);
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, settingsClip);
        try
        {
            for (int i = 0; i < SettingsGroups.Length; i++)
            {
                SettingsGroup group = (SettingsGroup)i;
                Rectangle area = GroupArea(group);
                if (!settingsView.Intersects(area))
                    continue;
                FillRounded(b, new Rectangle(area.X, area.Y + SettingsHeaderHeight, area.Width,
                    area.Height - SettingsHeaderHeight), TrackBackground, 12);
                if (group != SettingsGroup.Style || !editingColor.HasValue)
                    DrawGroupTitle(b, group, area);
            }
            if (settingsView.Intersects(styleArea))
            {
                DrawSettingsSample(b, styleStage, null);
                DrawStyle(b);
            }
            if (settingsView.Intersects(lyricsArea))
                DrawLyricSettings(b);
            if (settingsView.Intersects(particleArea))
            {
                DrawSettingsSample(b, particleStage, previewSeason);
                DrawParticles(b);
            }
            if (settingsView.Intersects(idleArea))
                DrawIdleSettings(b);
            if (settingsView.Intersects(cinematicArea))
                DrawCinematicSettings(b);
            if (settingsView.Intersects(shortcutArea))
                DrawShortcuts(b);
        }
        finally
        {
            b.End();
            device.ScissorRectangle = previous;
            b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        }
    }

    private void DrawGroupTitle(SpriteBatch b, SettingsGroup group, Rectangle area)
    {
        var (title, _, icon) = SettingsGroups[(int)group];
        int right = group switch
        {
            SettingsGroup.Style => styleAction.X,
            SettingsGroup.Particles => particlePreviewButton.X,
            SettingsGroup.Cinematic => cinematicAction.X,
            SettingsGroup.Shortcuts => resetShortcuts.X,
            _ => area.Right
        };
        DrawMenuIcon(b, icon, new Point(area.X + 10, area.Y + SettingsRowHeight / 2), AccentHover);
        var label = new Rectangle(area.X + 28, area.Y, right - area.X - 34, SettingsRowHeight);
        DrawLabel(b, T(title), label, MutedInk, 0.84f, shrinkToFit: true);
    }

    private void DrawSettingAction(SpriteBatch b, Rectangle button, string label, bool enabled = true)
    {
        bool active = enabled && button.Contains(hover);
        FillRounded(b, button, !enabled ? TrackBackground : active ? Accent : PlayingBackground, 8);
        button.Inflate(-5, 0);
        DrawLabel(b, label, button, !enabled ? MutedInk : active ? Color.White : AccentHover, 0.80f,
            centered: true, shrinkToFit: true);
    }

    private void DrawToggleRow(SpriteBatch b, Rectangle row, string title, bool enabled, bool focused)
    {
        var track = new Rectangle(row.Right - 50, row.Center.Y - 13, 50, 26);
        var label = new Rectangle(row.X, row.Y, track.Left - row.Left - 12, row.Height);
        DrawLabel(b, title, label, focused || row.Contains(hover) ? AccentHover : Ink, 0.88f, shrinkToFit: true);
        var knob = new Rectangle(enabled ? track.Right - 23 : track.X + 3, track.Y + 3, 20, 20);
        if (gardenMode)
        {
            FillRounded(b, track, enabled ? Accent : MutedInk, 4);
            DrawWoodKey(b, knob, enabled ? KeyFinish.Brass : KeyFinish.Maple, false);
            return;
        }
        FillRounded(b, track, enabled ? Accent : new Color(173, 179, 191), 13);
        FillRounded(b, knob, Surface, 10);
    }
}
