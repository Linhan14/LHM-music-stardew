using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private static readonly Color PlayerSurface = new(252, 239, 244);
    private Rectangle nowPlaying;
    private Rectangle progress;
    private Rectangle modeButton;
    private Rectangle previousTrack;
    private Rectangle playPause;
    private Rectangle nextTrack;
    private Rectangle queueButton;
    private bool queueOpen;
    private int queueFirstRow;
    private int queueSelection;

    private bool CanToggle => playback.Status != PlaybackStatus.Opening &&
        (playback.Song is not null || SelectedEntry?.Song is { CanPlay: true });

    private void LayoutPlayback(Rectangle area)
    {
        nowPlaying = area;
        bool compact = area.Height < 160;
        int timeWidth = Math.Min(58, area.Width / 5);
        progress = new Rectangle(area.X + timeWidth, area.Y + (compact ? 45 : 55), area.Width - timeWidth * 2, 26);

        int slot = Math.Min(90, (area.Width - 12) / 5);
        int rowY = area.Y + (compact ? 75 : 88);
        playPause = new Rectangle(area.Center.X - slot / 2, rowY, slot, 69);
        previousTrack = new Rectangle(playPause.X - slot, rowY, slot, playPause.Height);
        modeButton = new Rectangle(previousTrack.X - slot, rowY, slot, playPause.Height);
        nextTrack = new Rectangle(playPause.Right, rowY, slot, playPause.Height);
        queueButton = new Rectangle(nextTrack.Right, rowY, slot, playPause.Height);
    }

    private bool ClickPlayback(int x, int y)
    {
        if (modeButton.Contains(x, y))
            CyclePlaybackMode();
        else if (previousTrack.Contains(x, y))
            ChangeTrack(-1);
        else if (playPause.Contains(x, y))
        {
            if (CanToggle)
                Toggle();
        }
        else if (nextTrack.Contains(x, y))
            ChangeTrack(1);
        else if (queueButton.Contains(x, y))
            ToggleQueue();
        else if (progress.Contains(x, y) && playback.CanSeek)
            dragPosition = FractionAt(x);
        else
            return false;

        return true;
    }

    private void DrawPlayback(SpriteBatch b)
    {
        FillRounded(b, nowPlaying, PlayerSurface, 14);
        bool compact = nowPlaying.Height < 160;
        var heading = new Rectangle(nowPlaying.X + 14, nowPlaying.Y + (compact ? 3 : 7), nowPlaying.Width - 28, 25);
        DrawLabel(b, playback.Song?.Title ?? T("menu.choose"), heading, Ink, 1.06f, centered: true);
        if (playback.Song is { } song)
        {
            var details = new List<string>(3);
            if (song.Artist.Length > 0)
                details.Add(song.Artist);
            if (playback.Status is not (PlaybackStatus.Idle or PlaybackStatus.Playing))
                details.Add(T($"status.{playback.Status.ToString().ToLowerInvariant()}"));
            if (playback.QueueCount > 0)
            {
                details.Add(translations.Get("playlists.queue-progress", new
                {
                    current = playback.QueueIndex + 1,
                    total = playback.QueueCount
                }).ToString());
            }
            DrawLabel(b, string.Join("  ·  ", details), new Rectangle(heading.X, heading.Bottom, heading.Width, 18),
                MutedInk, 0.80f, centered: true);
        }

        DrawProgress(b);
        (TransportIcon modeIcon, string modeLabel) = playback.Mode switch
        {
            PlaybackMode.Shuffle => (TransportIcon.Shuffle, "playback.shuffle"),
            PlaybackMode.RepeatOne => (TransportIcon.RepeatOne, "playback.repeat-one"),
            _ => (TransportIcon.ListLoop, "playback.list-loop")
        };
        DrawControl(b, modeButton, modeIcon, modeLabel, enabled: true, selected: true);
        DrawControl(b, previousTrack, TransportIcon.Previous, "playback.previous", playback.CanChangeTrack);
        bool playing = playback.Status == PlaybackStatus.Playing;
        string playLabel = playing ? "menu.pause" : playback.Status == PlaybackStatus.Paused ? "menu.resume" : "menu.play";
        DrawControl(b, playPause, playing ? TransportIcon.Pause : TransportIcon.Play, playLabel, CanToggle, primary: true);
        DrawControl(b, nextTrack, TransportIcon.Next, "playback.next", playback.CanChangeTrack);
        DrawControl(b, queueButton, TransportIcon.Queue, "playback.queue", playback.QueueCount > 0, selected: queueOpen);
    }

    private void DrawProgress(SpriteBatch b)
    {
        long duration = playback.DurationMs;
        double fraction = dragPosition ?? (duration > 0 ? Math.Clamp((double)playback.PositionMs / duration, 0, 1) : 0);
        int barWidth = Math.Max(1, progress.Width - 16);
        int barX = progress.X + 8;
        int centerY = progress.Center.Y;
        int fillWidth = (int)Math.Round(fraction * barWidth);
        FillRounded(b, new Rectangle(barX, centerY - 2, barWidth, 4), Line, 2);
        FillRounded(b, new Rectangle(barX, centerY - 2, fillWidth, 4), Accent, 2);
        if (playback.CanSeek)
        {
            Color thumb = progress.Contains(hover) || dragPosition.HasValue ? Ink : Accent;
            FillRounded(b, new Rectangle(barX + fillWidth - 5, centerY - 5, 10, 10), thumb, 5);
        }

        long position = dragPosition.HasValue ? (long)(duration * fraction) : playback.PositionMs;
        DrawLabel(b, FormatTime(position), new Rectangle(nowPlaying.X, progress.Y, progress.X - nowPlaying.X, progress.Height),
            MutedInk, 0.76f, centered: true);
        DrawLabel(b, duration > 0 ? FormatTime(duration) : "--:--",
            new Rectangle(progress.Right, progress.Y, nowPlaying.Right - progress.Right, progress.Height),
            MutedInk, 0.76f, centered: true);
    }

    private void DrawControl(SpriteBatch b, Rectangle bounds, TransportIcon icon, string label, bool enabled,
        bool selected = false, bool primary = false)
    {
        bool hovered = enabled && bounds.Contains(hover);
        int size = Math.Min(bounds.Width, primary ? 50 : 39);
        var shape = new Rectangle(bounds.Center.X - size / 2, bounds.Y + 25 - size / 2, size, size);
        if (primary)
            FillRounded(b, shape, enabled ? (hovered ? AccentHover : Accent) : Line, size / 2);
        else if (selected || hovered)
            FillRounded(b, shape, hovered ? HoverBackground : PlayingBackground, 10);

        Color ink = enabled ? primary ? Color.White : selected ? AccentHover : Ink : MutedInk * 0.55f;
        DrawTransportIcon(b, icon, new Point(bounds.Center.X, bounds.Y + 25), ink);
        DrawLabel(b, T(label), new Rectangle(bounds.X + 1, bounds.Y + 51, bounds.Width - 2, 17),
            selected ? AccentHover : MutedInk, 0.74f, centered: true);
    }

    private static void DrawTransportIcon(SpriteBatch b, TransportIcon icon, Point center, Color ink)
    {
        int x = center.X;
        int y = center.Y;
        void Stroke(int x1, int y1, int x2, int y2)
        {
            Vector2 delta = new(x2 - x1, y2 - y1);
            b.Draw(Game1.staminaRect, new Vector2(x + x1, y + y1), new Rectangle(0, 0, 1, 1), ink,
                MathF.Atan2(delta.Y, delta.X), new Vector2(0, 0.5f), new Vector2(delta.Length(), 2), SpriteEffects.None, 0);
        }

        void Arrow(int tipX, int tipY, int direction)
        {
            Stroke(tipX - 4 * direction, tipY - 4, tipX, tipY);
            Stroke(tipX - 4 * direction, tipY + 4, tipX, tipY);
        }

        switch (icon)
        {
            case TransportIcon.Pause:
                FillRounded(b, new Rectangle(x - 7, y - 8, 5, 16), ink, 1);
                FillRounded(b, new Rectangle(x + 2, y - 8, 5, 16), ink, 1);
                break;
            case TransportIcon.Play:
                DrawTriangle(b, x + 1, y, 1, 17, ink);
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
        if (queueOpen)
            FocusCurrentQueueTrack();
    }

    private void ChangeTrack(int direction)
    {
        if (!playback.CanChangeTrack)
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
            FocusCurrentQueueTrack();
    }

    private void FocusCurrentQueueTrack()
    {
        queueSelection = playback.QueueIndex;
        queueFirstRow = Math.Clamp(queueSelection - visibleRows / 2, 0, Math.Max(0, playback.QueueCount - visibleRows));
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
        Math.Max(0, playback.QueueCount - visibleRows));

    private void MoveQueueSelection(int amount)
    {
        if (playback.QueueCount == 0)
            return;
        queueSelection = Math.Clamp(queueSelection + amount, 0, playback.QueueCount - 1);
        if (queueSelection < queueFirstRow)
            ScrollQueue(queueSelection - queueFirstRow);
        else if (queueSelection >= queueFirstRow + visibleRows)
            ScrollQueue(queueSelection - queueFirstRow - visibleRows + 1);
    }

    private void ClickQueue(int x, int y)
    {
        if (refresh.Contains(x, y))
            queueOpen = false;
        else if (playback.QueueCount > visibleRows && previousPage.Contains(x, y))
            ScrollQueue(-visibleRows);
        else if (playback.QueueCount > visibleRows && nextPage.Contains(x, y))
            ScrollQueue(visibleRows);
        else if (list.Contains(x, y))
        {
            int row = (y - list.Y) / RowHeight;
            if (GetRow(row).Contains(x, y))
                SelectQueuedSong(queueFirstRow + row);
        }
    }

    private void DrawQueue(SpriteBatch b)
    {
        DrawTab(b, playlistTab, T("playlists.account-tab"), false);
        DrawTab(b, searchTab, T("playlists.search-tab"), false);
        DrawButton(b, refresh, T("playlists.back"), true);
        string heading = translations.Get("playback.queue-title", new { count = playback.QueueCount }).ToString();
        DrawLabel(b, heading, new Rectangle(list.X, libraryHeading.Y, list.Width, libraryHeading.Height), Ink, 1.04f);
        if (playback.NoticeKey is { } key)
            DrawLabel(b, T(key), libraryStatus, MutedInk, 0.85f);

        int last = Math.Min(queueFirstRow + visibleRows, playback.QueueCount);
        for (int index = queueFirstRow; index < last; index++)
        {
            NeteaseSong song = playback.QueuedSong(index);
            DrawEntry(b, new LibraryEntry(song.Label, Song: song), GetRow(index - queueFirstRow), selected: index == queueSelection);
        }
        DrawPagination(b, queueFirstRow, last, playback.QueueCount);
    }

    private void DrawPagination(SpriteBatch b, int start, int end, int total)
    {
        if (total <= visibleRows)
            return;
        DrawButton(b, previousPage, T("menu.previous"), start > 0);
        DrawButton(b, nextPage, T("menu.next"), end < total);
        var caption = new Rectangle(previousPage.Right + 4, previousPage.Y,
            nextPage.Left - previousPage.Right - 8, previousPage.Height);
        DrawLabel(b, $"{start + 1}-{end} / {total}", caption, MutedInk, 0.85f, centered: true);
    }

    private enum TransportIcon { ListLoop, Shuffle, RepeatOne, Previous, Play, Pause, Next, Queue }
}
