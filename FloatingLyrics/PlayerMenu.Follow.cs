using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private int followVersionOffset;
    private Rectangle FollowRetry => WoodRect(880, 512, 160, 54);
    private string FollowStatus
    {
        get
        {
            if (playback.Song is null)
                return T("follow.waiting");
            string status = T(playback.Status == PlaybackStatus.Playing ? "status.playing" : "status.paused");
            if (playback.AutoSyncFollow)
                return status + "  ·  " + T("follow.synced");
            if (gardenMode && playback.CanAlignFollow && playback.HasFollowTimeline)
                return status + "  ·  " + T("follow.estimated");
            return status;
        }
    }

    private Rectangle FollowRow(int index)
    {
        int row = Math.Clamp(pageBody.Height / 6, 16, 48);
        return new Rectangle(pageBody.X, pageBody.Center.Y + (index - 3) * row, pageBody.Width, row);
    }

    private Rectangle FollowBar()
    {
        if (gardenMode)
            return progress;
        var bar = FollowRow(3);
        bar.Y -= bar.Height / 3;
        return bar;
    }

    private Rectangle FollowVersionButton(int index)
    {
        var row = gardenMode ? WoodRect(HomeOpening.X, 308, HomeOpening.Width, 54) : FollowRow(3);
        int count = playback.FollowVersions.Length > 2 ? 3 : 2;
        int width = gardenMode ? row.Width / 3 : Math.Min(112, row.Width / count);
        int start = row.Center.X - width * count / 2;
        return new Rectangle(start + width * index + 2, row.Y, width - 4, gardenMode ? row.Height : Math.Min(40, row.Height));
    }

    private void ClickFollow(int x, int y)
    {
        if (brand.Contains(x, y) || searchTab.Contains(x, y))
            SelectPage(PlayerPage.Home);
        else if (playlistTab.Contains(x, y))
        {
            // Leave external playback untouched and turn off automatic following
            // on the next save load. Keep the current page of signs in view.
            playback.Stop();
            OpenProviderPicker();
            saveProvider(MusicProvider.None);
        }
        else if (settingsTab.Contains(x, y))
            OpenSettings();
        else if (gardenMode && FollowRetry.Contains(x, y))
            playback.RetryFollow();
        else if ((gardenMode || page == PlayerPage.Home) && playback.CanAlignFollow && FollowBar().Contains(x, y))
            playback.AlignFollow((long)(FractionAt(FollowBar(), x) * playback.DurationMs));
        else if (page == PlayerPage.Settings)
            ClickSettings(x, y);
        else if (playback.FollowVersions is { Length: > 1 } versions)
        {
            if (versions.Length > 2 && FollowVersionButton(2).Contains(x, y))
                followVersionOffset = followVersionOffset + 2 < versions.Length ? followVersionOffset + 2 : 0;
            else
            {
                for (int i = 0; i < 2 && followVersionOffset + i < versions.Length; i++)
                    if (FollowVersionButton(i).Contains(x, y))
                    {
                        playback.RetryFollow(versions[followVersionOffset + i]);
                        followVersionOffset = 0;
                        break;
                    }
            }
        }
    }

    // Keep the platform footer's record, metadata and progress bar. There are
    // no transport, queue or volume commands for the external player.
    private void DrawFollowControls(SpriteBatch b)
    {
        var label = WoodRect(485, 505, 322, 43);
        if (playback.Song is null)
            DrawMenuIcon(b, MenuIcon.Wave, label.Center, Brass);
        else
            text.DrawSignLabel(b, FollowStatus, label, Cream, Math.Max(12, label.Height * 4 / 9));
        var face = DrawWoodKey(b, FollowRetry, KeyFinish.Brass, FollowRetry.Contains(hover));
        text.DrawSignLabel(b, T("follow.retry"), face, Ink, Math.Max(12, face.Height * 2 / 5));
        if (playback.CanAlignFollow && progress.Contains(hover))
            DrawPlaybackTip(b, hover.X, FollowAlignmentText());
        else if (OverRecord(hover.X, hover.Y) || FollowRetry.Contains(hover))
            DrawPlaybackTip(b, hover.X, T("follow.hint"), wide: true);
    }

    private string FollowAlignmentText() => T("follow.align-at") + " " +
        FormatTime((long)(FractionAt(FollowBar(), hover.X) * playback.DurationMs));

    private void DrawFollow(SpriteBatch b)
    {
        var versions = playback.FollowVersions;
        if (followVersionOffset >= versions.Length)
            followVersionOffset = 0;
        if (gardenMode)
            DrawGardenFollow(b, playback.Song, versions.Length > 1);
        else
            DrawCompactFollow(b, playback.Song, versions.Length > 1);

        if (versions.Length <= 1)
            return;
        for (int i = 0; i < 2 && followVersionOffset + i < versions.Length; i++)
            DrawButton(b, FollowVersionButton(i), FormatTime(versions[followVersionOffset + i]), true);
        if (versions.Length > 2)
            DrawButton(b, FollowVersionButton(2), T("follow.more"), true);
    }

    private (string? Text, Color Ink, float Scale) FollowCaption()
    {
        if (playback.Status == PlaybackStatus.Playing)
        {
            if (playback.HasFollowTimeline && playback.PositionMs < playback.DurationMs &&
                playback.Timeline.At(playback.PositionMs, out _) is { } cue)
                return (cue.Text, AccentHover, 1.02f);
            if (playback.MatchingLyrics)
                return (T("follow.matching"), MutedInk, .86f);
        }
        if (!playback.MatchingLyrics && !playback.HasFollowLyrics)
            return (T("follow.unmatched"), MutedInk, .86f);
        if (playback.CanAlignFollow && !playback.HasFollowTimeline)
            return (T("follow.align"), Ink, .86f);
        return default;
    }

    private string? FollowAlignmentHint => playback.CanAlignFollow && playback.HasFollowLyrics
        ? playback.HasFollowTimeline ? "follow.adjust" : "follow.auto"
        : null;

    private void DrawGardenFollow(SpriteBatch b, MusicSong? song, bool choosingVersion)
    {
        Rectangle Line(int y, int height) => WoodRect(HomeOpening.X, y, HomeOpening.Width, height);
        void Subtitle(string value, int y, int size)
        {
            var area = Line(y, 40);
            DrawSkyText(b, value, area, Math.Max(12, area.Height * size / 40));
        }

        DrawGardenHeading(b, song?.Title ?? FollowStatus);
        if (song is null)
        {
            Subtitle(T(playback.NoticeKey ?? "follow.start"), 238, 22);
            Subtitle(T("follow.system"), 284, 18);
            return;
        }
        if (song.Artist.Length > 0)
            Subtitle(song.Artist, 220, 22);
        if (choosingVersion)
        {
            Subtitle(T("follow.version"), 266, 18);
            return;
        }

        var caption = FollowCaption();
        if (caption.Text is not null)
        {
            var area = Line(279, 60);
            DrawInset(b, area, false);
            area.Inflate(-8, 0);
            text.DrawSignLabel(b, caption.Text, area, caption.Ink, Math.Max(13, (int)(area.Height * .4f * caption.Scale)));
        }
        // Only show extra instructions when the player needs local alignment.
        if (FollowAlignmentHint is { } instruction)
        {
            var hint = Line(352, 38);
            FillRounded(b, hint, SkyInk * .82f, 5);
            hint.Inflate(-4, 0);
            text.DrawSignLabel(b, T(instruction), hint, Color.White, Math.Max(12, hint.Height * 9 / 20));
        }
    }

    private void DrawCompactFollow(SpriteBatch b, MusicSong? song, bool choosingVersion)
    {
        void Label(int line, string value, Color color, float scale)
        {
            if (pageBody.Width < 330 && (song is null || line >= 2))
                text.DrawSignLabel(b, value, FollowRow(line), color, 14);
            else
                DrawLabel(b, value, FollowRow(line), color, scale, centered: true, shrinkToFit: true);
        }

        DrawLabel(b, FollowStatus, pageTitle, Ink, 1.14f, shrinkToFit: true);
        Label(5, T(FollowAlignmentHint ?? "follow.hint"), MutedInk, .79f);
        if (song is null)
        {
            Label(1, T(playback.NoticeKey ?? "follow.start"), Ink, 1.02f);
            Label(2, T("follow.system"), MutedInk, .88f);
            return;
        }
        Label(0, song.Title, Ink, 1.23f);
        Label(1, song.Artist, MutedInk, .95f);
        if (choosingVersion)
        {
            Label(2, T("follow.version"), Ink, .9f);
            return;
        }
        long duration = playback.DurationMs;
        string elapsed = playback.HasFollowTimeline ? FormatTime(playback.PositionMs) : "--:--";
        if (playback.CanAlignFollow && playback.HasFollowTimeline)
            elapsed = T("follow.estimated") + " " + elapsed;
        var bar = FollowBar();
        if (playback.CanAlignFollow && bar.Contains(hover))
            elapsed = FollowAlignmentText();
        Label(2, elapsed + "  /  " + (duration > 0 ? FormatTime(duration) : "--:--"), MutedInk, .85f);
        if (duration > 0)
            DrawSlider(b, bar, playback.PositionMs / (double)duration, playback.CanAlignFollow, false);
        var caption = FollowCaption();
        if (caption.Text is not null)
            Label(4, caption.Text, caption.Ink, caption.Scale);
    }
}
