using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private Rectangle nowPlaying;
    private Rectangle playingBadge;
    private Rectangle playingTitle;
    private Rectangle playingDetail;
    private Rectangle progress;
    private Rectangle elapsedTime;
    private Rectangle totalTime;
    private Rectangle modeButton;
    private Rectangle previousTrack;
    private Rectangle playPause;
    private Rectangle nextTrack;
    private Rectangle volumeButton;
    private Rectangle volumeSlider;
    private bool draggingVolume;
    private long volumeFeedbackUntil;
    private Rectangle queueButton;
    private Rectangle queuePanel;
    private Rectangle queueTitle;
    private Rectangle queueClose;
    private TrackTable queueTable;
    private bool queueOpen;
    private int queueFirstRow;
    private int queueSelection;
    private MusicSong? queueTrack;
    private PlaybackMode queueMode;

    private bool CanToggle => !playback.IsListening && (playback.Song is not null ||
        IsLibraryPage && !accountOpen && SelectedEntry?.Song is { CanPlay: true });

    private void LayoutPlayback(Rectangle area)
    {
        FinishVolumeDrag();
        nowPlaying = area;
        if (gardenMode)
            LayoutGardenPlayback();
        else
            LayoutStandardPlayback(area);
        if (TogetherVisible)
            LayoutTogether();

        int popoverWidth = Math.Min(440, Math.Max(1, main.Width - 20));
        int popoverTop = Math.Max(main.Top + 6, close.Bottom + 4);
        int popoverHeight = Math.Min(330, Math.Max(1, area.Y - popoverTop - 7));
        queuePanel = new Rectangle(main.Right - popoverWidth - 10, area.Y - popoverHeight - 7, popoverWidth, popoverHeight);
        queueClose = new Rectangle(queuePanel.Right - 42, queuePanel.Y + 7, 34, 34);
        queueTitle = new Rectangle(queuePanel.X + 12, queueClose.Y, queueClose.X - queuePanel.X - 20, queueClose.Height);
        queueTable = LayoutTable(new Rectangle(queueTitle.X, queueTitle.Bottom + 5, queuePanel.Width - 24,
            queuePanel.Bottom - queueTitle.Bottom - 15));
    }

    private void LayoutStandardPlayback(Rectangle area)
    {
        bool compact = area.Height > 92;
        int extra = compact && TogetherVisible ? 90 : 0;
        int slot = Math.Min(48, Math.Max(1, (area.Width - 16 - extra) / 4));
        int rowY = area.Y + (compact ? 36 : 8);
        playPause = new Rectangle(area.Center.X - slot / 2, rowY, slot, compact ? 42 : 46);
        if (extra > 0)
            playPause.X = area.Center.X - extra / 2;
        previousTrack = new Rectangle(playPause.X - slot, rowY, slot, playPause.Height);
        modeButton = new Rectangle(previousTrack.X - slot, rowY, slot, playPause.Height);
        nextTrack = new Rectangle(playPause.Right, rowY, slot, playPause.Height);

        int progressGroup = compact ? area.Width - 16 : Math.Min(454, area.Width * 48 / 100);
        int clockWidth = Math.Min(49, progressGroup / 5);
        int groupX = area.Center.X - progressGroup / 2;
        elapsedTime = new Rectangle(groupX, playPause.Bottom + 1, clockWidth, 25);
        progress = new Rectangle(elapsedTime.Right, elapsedTime.Y, progressGroup - clockWidth * 2, elapsedTime.Height);
        totalTime = new Rectangle(progress.Right, elapsedTime.Y, clockWidth, elapsedTime.Height);

        int badgeSize = compact ? 30 : 40;
        int badgeY = compact ? area.Y + 5 : area.Center.Y - badgeSize / 2;
        playingBadge = new Rectangle(area.X + (compact ? 10 : 18), badgeY, badgeSize, badgeSize);
        int labelX = playingBadge.Right + 10;

        int buttonSize = compact ? 34 : 40;
        int controlsY = compact ? area.Y + 2 : area.Center.Y - buttonSize / 2;
        int controlsRight = area.Right - 10;
        int available = controlsRight - (compact ? labelX + 100 : totalTime.Right + 8);
        int queueWidth = available >= 208 ? 88 : buttonSize;
        queueButton = new Rectangle(controlsRight - queueWidth, controlsY, queueWidth, buttonSize);
        int sliderWidth = Math.Clamp(available - queueWidth - buttonSize - 4, 52, 116);
        volumeSlider = new Rectangle(queueButton.X - 4 - sliderWidth, controlsY, sliderWidth, buttonSize);
        volumeButton = new Rectangle(volumeSlider.X - buttonSize, controlsY, buttonSize, buttonSize);

        int labelRight = compact ? volumeButton.X - 8 : Math.Min(groupX - 8, modeButton.X - 8);
        playingTitle = new Rectangle(labelX, badgeY - (compact ? 2 : 3), labelRight - labelX, compact ? 20 : 24);
        playingDetail = new Rectangle(labelX, playingTitle.Bottom, playingTitle.Width, compact ? 17 : 22);
    }

    private bool ClickPlayback(int x, int y)
    {
        if (modeButton.Contains(x, y))
            CyclePlaybackMode();
        else if (previousTrack.Contains(x, y))
            ChangeTrack(-1);
        else if (playPause.Contains(x, y) || gardenMode && OverRecord(x, y))
        {
            if (CanToggle)
                Toggle();
        }
        else if (nextTrack.Contains(x, y))
            ChangeTrack(1);
        else if (volumeButton.Contains(x, y))
        {
            int restore = config.MusicVolume > 0 ? config.MusicVolume : 100;
            SetVolume(playback.Volume > 0 ? 0 : restore);
        }
        else if (volumeSlider.Contains(x, y))
        {
            dragPosition = null;
            draggingVolume = true;
            SetVolumeAt(x);
        }
        else if (queueButton.Contains(x, y))
            ToggleQueue();
        else if (progress.Contains(x, y) && playback.CanSeek)
            dragPosition = FractionAt(progress, x);
        else
            return false;

        return true;
    }

    private void SetVolumeAt(int x) =>
        playback.Volume = (int)Math.Round(FractionAt(volumeSlider, x) * 100);

    private void FinishVolumeDrag()
    {
        if (!draggingVolume)
            return;
        draggingVolume = false;
        saveVolume(playback.Volume);
    }

    private void AdjustVolume(int steps)
    {
        if (!draggingVolume)
            SetVolume(playback.Volume + steps * 5);
    }

    private void SetVolume(int level)
    {
        playback.Volume = level;
        saveVolume(playback.Volume);
        volumeFeedbackUntil = Environment.TickCount64 + 950;
    }

    private void DrawPlayback(SpriteBatch b)
    {
        if (gardenMode)
            DrawRecordDetails(b);
        else
        {
            Fill(b, new Rectangle(nowPlaying.X, nowPlaying.Y, nowPlaying.Width, 1), Line);
            FillRounded(b, playingBadge, PlayingBackground, 10);
            DrawMenuIcon(b, MenuIcon.Disc, playingBadge.Center, AccentHover);
        }
        Rectangle title = gardenMode && playback.Song is null ? Rectangle.Union(playingTitle, playingDetail) : playingTitle;
        float scale = gardenMode ? Math.Clamp(width / 1000f, .61f, 1f) : 1;
        DrawLabel(b, playback.Song?.Title ?? T(IsFollowing ? "follow.no-track" : "menu.choose"), title, gardenMode ? Cream : Ink, .96f * scale,
            shrinkToFit: gardenMode && playback.Song is null);
        if (playback.Song is { } song)
        {
            var details = new List<string>(3);
            if (song.Artist.Length > 0)
                details.Add(song.Artist);
            if (playback.NoticeKey is { } key)
                details.Insert(0, T(key));
            else if (!IsFollowing && playback.Status is not (PlaybackStatus.Idle or PlaybackStatus.Playing))
                details.Add(T($"status.{playback.Status.ToString().ToLowerInvariant()}"));
            if (playback.QueueIndex >= 0)
            {
                string progressKey = playback.Mode == PlaybackMode.Heart ? "playback.heart-progress" : "playlists.queue-progress";
                details.Add(translations.Get(progressKey, new
                {
                    current = playback.QueueIndex + 1,
                    total = playback.QueueCount
                }).ToString());
            }
            DrawLabel(b, string.Join("  ·  ", details), playingDetail, gardenMode ? ConsoleText : MutedInk, .75f * scale);
        }

        DrawProgress(b);
        if (IsFollowing)
        {
            DrawFollowControls(b);
            return;
        }
        (TransportIcon modeIcon, string modeLabel) = playback.Mode switch
        {
            PlaybackMode.Shuffle => (TransportIcon.Shuffle, "playback.shuffle"),
            PlaybackMode.RepeatOne => (TransportIcon.RepeatOne, "playback.repeat-one"),
            PlaybackMode.Heart => (TransportIcon.Heart, "playback.heart"),
            _ => (TransportIcon.ListLoop, "playback.list-loop")
        };
        bool overMode = modeButton.Contains(hover);
        bool otherTip = (nowPlaying.Contains(hover) && !overMode) || draggingVolume || Environment.TickCount64 < volumeFeedbackUntil;
        string? heartHint = otherTip ? null : playback.HeartNotice;
        if (heartHint == "playback.heart-loading" && (overMode || queueOpen))
            heartHint = null;
        DrawControl(b, modeButton, modeIcon, heartHint is null ? modeLabel : null,
            enabled: !playback.IsListening, selected: !playback.IsListening);
        if (heartHint is not null)
            DrawPlaybackTip(b, modeButton.Center.X, T(heartHint), wide: true);
        DrawControl(b, previousTrack, TransportIcon.Previous, "playback.previous", playback.CanStep(-1));
        bool playing = playback.WantsPlaying;
        string playLabel = playing ? "menu.pause" : playback.Status == PlaybackStatus.Paused ? "menu.resume" : "menu.play";
        DrawControl(b, playPause, playing ? TransportIcon.Pause : TransportIcon.Play, playLabel, CanToggle, primary: true);
        DrawControl(b, nextTrack, TransportIcon.Next, "playback.next", playback.CanStep(1));
        DrawVolume(b);
        if (playback.IsListening && (modeButton.Contains(hover) || previousTrack.Contains(hover) ||
            playPause.Contains(hover) || nextTrack.Contains(hover) || progress.Contains(hover) || gardenMode && OverRecord(hover.X, hover.Y)))
            DrawPlaybackTip(b, playPause.Center.X, T("together.guest"), wide: true);
        bool queueEnabled = playback.QueueCount > 0;
        if (gardenMode || queueButton.Width == queueButton.Height)
        {
            DrawControl(b, queueButton, TransportIcon.Queue, "playback.queue", queueEnabled, selected: queueOpen);
            return;
        }
        if (queueOpen || queueEnabled && queueButton.Contains(hover))
            FillRounded(b, queueButton, PlayingBackground, 8);
        Color queueColor = queueOpen ? AccentHover : queueEnabled ? MutedInk : MutedInk * 0.55f;
        DrawTransportIcon(b, TransportIcon.Queue, new Point(queueButton.X + 19, queueButton.Center.Y), queueColor);
        DrawLabel(b, T("playback.queue"), new Rectangle(queueButton.X + 33, queueButton.Y, queueButton.Width - 37, queueButton.Height),
            queueColor, 0.86f);
    }

    private void DrawProgress(SpriteBatch b)
    {
        long duration = playback.DurationMs;
        double fraction = dragPosition ?? (duration > 0 ? Math.Clamp((double)playback.PositionMs / duration, 0, 1) : 0);
        DrawSlider(b, progress, fraction, playback.CanSeek || playback.CanAlignFollow, dragPosition.HasValue);
        long position = dragPosition.HasValue ? (long)(duration * fraction) : playback.PositionMs;
        Color timeInk = gardenMode ? ConsoleText : MutedInk;
        string elapsed = IsFollowing && !playback.HasFollowTimeline ? "--:--" : FormatTime(position);
        DrawLabel(b, elapsed, elapsedTime, timeInk, .76f, centered: true, shrinkToFit: gardenMode);
        DrawLabel(b, duration > 0 ? FormatTime(duration) : "--:--", totalTime, timeInk, .76f, centered: true, shrinkToFit: gardenMode);
    }

    private void DrawVolume(SpriteBatch b)
    {
        TransportIcon speaker = playback.Volume switch
        {
            0 => TransportIcon.Muted,
            <= 50 => TransportIcon.VolumeLow,
            _ => TransportIcon.VolumeHigh
        };
        bool onButton = volumeButton.Contains(hover);
        if (onButton && !gardenMode)
            FillRounded(b, volumeButton, PlayingBackground, 8);
        DrawTransportIcon(b, speaker, volumeButton.Center, gardenMode ? (onButton ? Brass : Cream) : onButton ? AccentHover : MutedInk);
        DrawSlider(b, volumeSlider, playback.Volume / 100d, true, draggingVolume);
        if (draggingVolume || volumeSlider.Contains(hover) || Environment.TickCount64 < volumeFeedbackUntil)
            DrawPlaybackTip(b, volumeSlider.Center.X, $"{T("playback.volume")} {playback.Volume}%");
        else if (onButton)
            DrawPlaybackTip(b, volumeButton.Center.X, T(playback.Volume == 0 ? "playback.unmute" : "playback.mute"));
    }

    private void DrawSlider(SpriteBatch b, Rectangle bounds, double fraction, bool enabled, bool dragging)
    {
        int barWidth = Math.Max(1, bounds.Width - 16);
        int barX = bounds.X + 8;
        int centerY = bounds.Center.Y;
        int fillWidth = (int)Math.Round(fraction * barWidth);
        if (gardenMode)
        {
            Fill(b, new Rectangle(barX, centerY - 3, barWidth, 6), new Color(18, 57, 53));
            Fill(b, new Rectangle(barX, centerY - 1, barWidth, 3), new Color(94, 145, 122));
            Fill(b, new Rectangle(barX, centerY - 2, fillWidth, 4), Brass);
            if (enabled)
            {
                int x = barX + fillWidth;
                Fill(b, new Rectangle(x - 5, centerY - 5, 10, 12), new Color(132, 71, 27));
                Fill(b, new Rectangle(x - 5, centerY - 5, 10, 10), bounds.Contains(hover) || dragging ? Cream : Brass);
                Fill(b, new Rectangle(x - 4, centerY - 4, 8, 2), Cream);
            }
            return;
        }
        FillRounded(b, new Rectangle(barX, centerY - 2, barWidth, 4), RowLine, 2);
        FillRounded(b, new Rectangle(barX, centerY - 2, fillWidth, 4), Accent, 2);
        if (enabled)
        {
            Color thumb = bounds.Contains(hover) || dragging ? Ink : Accent;
            FillRounded(b, new Rectangle(barX + fillWidth - 5, centerY - 5, 10, 10), thumb, 5);
        }
    }

    private void DrawControl(SpriteBatch b, Rectangle bounds, TransportIcon icon, string? label, bool enabled,
        bool selected = false, bool primary = false)
    {
        bool hovered = enabled && bounds.Contains(hover);
        if (gardenMode)
        {
            var center = bounds.Center;
            Color tint = hovered || selected ? Brass : enabled ? Cream : ConsoleText * .68f;
            if (primary)
            {
                center = DrawWoodKey(b, bounds, KeyFinish.Brass, hovered).Center;
                tint = enabled ? Ink : MutedInk;
            }
            if (icon == TransportIcon.Heart)
                tint = hovered ? new Color(255, 187, 166) : new Color(255, 118, 117);
            DrawTransportIcon(b, icon, center, tint, Math.Min(17, bounds.Width * 2 / 5));
            if (hovered && label is not null)
                DrawPlaybackTip(b, center.X, T(label));
            return;
        }
        int size = Math.Min(bounds.Width, primary ? 40 : 34);
        var shape = new Rectangle(bounds.Center.X - size / 2, bounds.Center.Y - size / 2, size, size);
        if (primary)
            FillRounded(b, shape, enabled ? (hovered ? AccentHover : Accent) : Line, size / 2);
        else if (hovered)
            FillRounded(b, shape, PlayingBackground, 8);

        Color ink = enabled ? primary ? Color.White : selected ? AccentHover : Ink : MutedInk * 0.55f;
        DrawTransportIcon(b, icon, bounds.Center, icon == TransportIcon.Heart ? new Color(198, 48, 84) : ink);
        if (hovered && label is not null)
            DrawPlaybackTip(b, bounds.Center.X, T(label));
    }

    private void DrawPlaybackTip(SpriteBatch b, int centerX, string label, bool wide = false)
    {
        int tipWidth = Math.Min(wide ? 328 : 124, panel.Width - 12);
        int x = Math.Clamp(centerX - tipWidth / 2, panel.X + 6, panel.Right - tipWidth - 6);
        var tip = new Rectangle(x, nowPlaying.Y - 34, tipWidth, 28);
        FillRounded(b, tip, Ink, 6);
        if (wide)
        {
            tip.Inflate(-6, 0);
            text.DrawSignLabel(b, label, tip, Color.White, 14);
        }
        else
            DrawLabel(b, label, tip, Color.White, 0.79f, centered: true);
    }

    private static void DrawTransportIcon(SpriteBatch b, TransportIcon icon, Point center, Color ink, int playSize = 17)
    {
        int x = center.X;
        int y = center.Y;
        void Stroke(int x1, int y1, int x2, int y2) =>
            DrawStroke(b, new Vector2(x + x1, y + y1), new Vector2(x + x2, y + y2), ink);

        void Arrow(int tipX, int tipY, int direction)
        {
            Stroke(tipX - 4 * direction, tipY - 4, tipX, tipY);
            Stroke(tipX - 4 * direction, tipY + 4, tipX, tipY);
        }

        switch (icon)
        {
            case TransportIcon.Heart:
                int unit = playSize < 13 ? 1 : 2;
                void HeartBar(int left, int top, int w, int h, Color color) =>
                    Fill(b, new Rectangle(x + left * unit, y + top * unit, w * unit, h * unit), color);
                HeartBar(-4, -4, 3, 1, ink);
                HeartBar(1, -4, 3, 1, ink);
                HeartBar(-5, -3, 5, 1, ink);
                HeartBar(1, -3, 5, 1, ink);
                HeartBar(-5, -2, 11, 3, ink);
                for (int i = 1; i <= 5; i++)
                    HeartBar(i - 5, i, 11 - 2 * i, 1, ink);
                HeartBar(-3, -3, 2, 1, Color.White * .8f);
                HeartBar(-4, -2, 1, 1, Color.White * .65f);
                break;
            case TransportIcon.Pause:
                int bar = playSize / 3;
                int half = playSize / 2;
                FillRounded(b, new Rectangle(x - bar - 2, y - half, bar, half * 2), ink, 1);
                FillRounded(b, new Rectangle(x + 2, y - half, bar, half * 2), ink, 1);
                break;
            case TransportIcon.Play:
                DrawTriangle(b, x + 1, y, 1, playSize, ink);
                break;
            case TransportIcon.Previous:
            case TransportIcon.Next:
                int direction = icon == TransportIcon.Previous ? -1 : 1;
                DrawTriangle(b, x - direction, y, direction, 12, ink);
                FillRounded(b, new Rectangle(x + 7 * direction - 1, y - 7, 3, 14), ink, 1);
                break;
            case TransportIcon.Shuffle:
                Stroke(-10, 6, -6, 6);
                Stroke(-6, 6, 6, -6);
                Stroke(6, -6, 10, -6);
                Arrow(10, -6, 1);
                Stroke(-10, -6, -6, -6);
                Stroke(-6, -6, -2, -2);
                Stroke(2, 2, 6, 6);
                Stroke(6, 6, 10, 6);
                Arrow(10, 6, 1);
                break;
            case TransportIcon.ListLoop:
            case TransportIcon.RepeatOne:
                Stroke(-10, 0, -10, -3);
                Stroke(-10, -3, -6, -7);
                Stroke(-6, -7, 10, -7);
                Arrow(10, -7, 1);
                Stroke(10, 0, 10, 3);
                Stroke(10, 3, 6, 7);
                Stroke(6, 7, -10, 7);
                Arrow(-10, 7, -1);
                if (icon == TransportIcon.RepeatOne)
                {
                    Stroke(-3, -1, 0, -3);
                    Stroke(0, -3, 0, 4);
                }
                break;
            case TransportIcon.VolumeHigh:
            case TransportIcon.VolumeLow:
            case TransportIcon.Muted:
                Stroke(-10, -3, -6, -3);
                Stroke(-10, -3, -10, 3);
                Stroke(-10, 3, -6, 3);
                Stroke(-6, -3, -1, -8);
                Stroke(-1, -8, -1, 8);
                Stroke(-1, 8, -6, 3);
                if (icon == TransportIcon.Muted)
                {
                    Stroke(3, -3, 9, 3);
                    Stroke(3, 3, 9, -3);
                    break;
                }
                Stroke(3, -4, 5, -1);
                Stroke(5, -1, 5, 1);
                Stroke(5, 1, 3, 4);
                if (icon == TransportIcon.VolumeHigh)
                {
                    Stroke(7, -7, 10, -2);
                    Stroke(10, -2, 10, 2);
                    Stroke(10, 2, 7, 7);
                }
                break;
            case TransportIcon.Queue:
                for (int row = -6; row <= 6; row += 6)
                {
                    FillRounded(b, new Rectangle(x - 10, y + row - 1, 3, 2), ink, 1);
                    FillRounded(b, new Rectangle(x - 4, y + row - 1, 14, 2), ink, 1);
                }
                break;
        }
    }

    private static void DrawTriangle(SpriteBatch b, int x, int y, int direction, int size, Color ink)
    {
        for (int column = 0; column < size; column++)
        {
            int half = (size - column) / 2;
            Fill(b, new Rectangle(x + (column - size / 2) * direction, y - half, 1, 2 * half + 1), ink);
        }
    }

    private void CyclePlaybackMode()
    {
        playback.CycleMode();
        if (playback.QueueCount == 0)
            queueOpen = false;
        else if (queueOpen)
            FocusCurrentQueueTrack();
    }

    private void ChangeTrack(int direction)
    {
        if (!playback.CanStep(direction))
            return;
        dragPosition = null;
        notice = null;
        playback.ChangeTrack(direction);
        if (queueOpen)
            FocusCurrentQueueTrack();
    }

    private void ToggleQueue()
    {
        if (playback.QueueCount == 0)
            return;
        queueOpen = !queueOpen;
        if (queueOpen)
        {
            CloseAccountPanel();
            FocusCurrentQueueTrack();
        }
    }

    private void FocusCurrentQueueTrack()
    {
        queueTrack = playback.Song;
        queueMode = playback.Mode;
        queueSelection = Math.Max(0, playback.QueueIndex);
        queueFirstRow = Math.Clamp(queueSelection - queueTable.Capacity / 2, 0, Math.Max(0, playback.QueueCount - queueTable.Capacity));
    }

    private void SelectQueuedSong(int index)
    {
        if (index < 0 || index >= playback.QueueCount)
            return;
        queueSelection = index;
        dragPosition = null;
        notice = null;
        playback.PlayQueued(index);
    }

    private void ScrollQueue(int amount) => queueFirstRow = Math.Clamp(queueFirstRow + amount, 0,
        Math.Max(0, playback.QueueCount - queueTable.Capacity));

    private void MoveQueueSelection(int amount)
    {
        if (playback.QueueCount == 0)
            return;
        queueSelection = Math.Clamp(queueSelection + amount, 0, playback.QueueCount - 1);
        if (queueSelection < queueFirstRow)
            ScrollQueue(queueSelection - queueFirstRow);
        else if (queueSelection >= queueFirstRow + queueTable.Capacity)
            ScrollQueue(queueSelection - queueFirstRow - queueTable.Capacity + 1);
    }

    private void ClickQueue(int x, int y)
    {
        if (queueClose.Contains(x, y))
            queueOpen = false;
        else if (playback.QueueCount > queueTable.Capacity && queueTable.Previous.Contains(x, y))
            ScrollQueue(-queueTable.Capacity);
        else if (playback.QueueCount > queueTable.Capacity && queueTable.Next.Contains(x, y))
            ScrollQueue(queueTable.Capacity);
        else if (queueTable.HitRow(x, y) is int row)
            SelectQueuedSong(queueFirstRow + row);
    }

    private void DrawQueue(SpriteBatch b)
    {
        var shadow = new Rectangle(queuePanel.X - 1, queuePanel.Y + 4, queuePanel.Width + 2, queuePanel.Height);
        FillRounded(b, shadow, Ink * 0.18f, 12);
        FillRounded(b, queuePanel, Line, 12);
        Rectangle inside = queuePanel;
        inside.Inflate(-1, -1);
        FillRounded(b, inside, Surface, 11);
        if (queueClose.Contains(hover))
            FillRounded(b, queueClose, PlayingBackground, 7);
        DrawMenuIcon(b, MenuIcon.Close, queueClose.Center, MutedInk);
        string heading = translations.Get(playback.Mode == PlaybackMode.Heart ? "playback.heart-queue" : "playback.queue-title",
            new { count = playback.QueueCount }).ToString();
        DrawLabel(b, heading, queueTitle, Ink, 1.04f);
        if (queueTable.Header.Height > 0)
            DrawTableHeader(b, queueTable.Header, songs: true);

        int last = Math.Min(queueFirstRow + queueTable.Capacity, playback.QueueCount);
        for (int index = queueFirstRow; index < last; index++)
        {
            MusicSong song = playback.QueuedSong(index);
            DrawEntry(b, new LibraryEntry(song.Label, Song: song), queueTable.Row(index - queueFirstRow), selected: index == queueSelection);
        }
        DrawPagination(b, queueTable, queueFirstRow, last, playback.QueueCount);
    }

    private void DrawPagination(SpriteBatch b, TrackTable table, int start, int end, int total)
    {
        if (total <= table.Capacity)
            return;
        DrawButton(b, table.Previous, T("menu.previous"), start > 0);
        DrawButton(b, table.Next, T("menu.next"), end < total);
        var caption = new Rectangle(table.Previous.Right + 4, table.Previous.Y,
            table.Next.Left - table.Previous.Right - 8, table.Previous.Height);
        DrawLabel(b, $"{start + 1}-{end} / {total}", caption, MutedInk, 0.85f, centered: true, shrinkToFit: true);
    }

    private enum TransportIcon { ListLoop, Shuffle, RepeatOne, Heart, Previous, Play, Pause, Next, VolumeHigh, VolumeLow, Muted, Queue }
}
