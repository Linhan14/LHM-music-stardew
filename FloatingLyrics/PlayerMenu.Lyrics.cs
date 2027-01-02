using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private enum LyricControl { KeepLevel, PinToBottom, GameMenu, CutsceneLyrics, CutsceneMusic }
    private const int LyricRowCount = (int)LyricControl.CutsceneMusic + 1;
    private LyricControl lyricFocus;

    private Rectangle LyricRow(LyricControl control)
    {
        Rectangle rows = SettingsRows(lyricsArea);
        return new Rectangle(rows.X, rows.Y + (int)control * SettingsRowStep, rows.Width, SettingsRowHeight);
    }

    private void ToggleLyricSetting(LyricControl control)
    {
        lyricFocus = control;
        switch (control)
        {
            case LyricControl.KeepLevel:
                saveStyle(config.Style with { KeepFloatingLyricsLevel = !config.KeepFloatingLyricsLevel });
                break;
            case LyricControl.PinToBottom:
                saveStyle(config.Style with { PinLyricsToBottom = !config.PinLyricsToBottom });
                break;
            case LyricControl.GameMenu:
                saveShowLyricsInGameMenu(!config.ShowLyricsInGameMenu);
                break;
            case LyricControl.CutsceneLyrics:
                saveHideLyricsDuringCutscenes(!config.HideLyricsDuringCutscenes);
                break;
            case LyricControl.CutsceneMusic:
                savePauseMusicDuringCutscenes(!config.PauseMusicDuringCutscenes);
                break;
        }
    }

    private void ClickLyricSettings(int x, int y)
    {
        for (int i = 0; i < LyricRowCount; i++)
        {
            var control = (LyricControl)i;
            if (LyricRow(control).Contains(x, y))
            {
                ToggleLyricSetting(control);
                return;
            }
        }
    }

    private bool HandleLyricKey(Keys key)
    {
        if (key is Keys.Up or Keys.Down)
        {
            int step = key == Keys.Up ? LyricRowCount - 1 : 1;
            lyricFocus = (LyricControl)(((int)lyricFocus + step) % LyricRowCount);
            return true;
        }
        if (key is not (Keys.Enter or Keys.Space or Keys.Left or Keys.Right))
            return false;
        ToggleLyricSetting(lyricFocus);
        return true;
    }

    private void DrawLyricSettings(SpriteBatch b)
    {
        void Toggle(LyricControl control, string key, bool enabled) =>
            DrawToggleRow(b, LyricRow(control), T(key), enabled, settingsGroup == SettingsGroup.Lyrics && lyricFocus == control);

        Rectangle last = LyricRow(LyricControl.CutsceneMusic);
        bool compact = last.Width < 230;
        Toggle(LyricControl.KeepLevel, last.Width < 260 ? "style.keep-level-short" : "style.keep-level",
            config.KeepFloatingLyricsLevel);
        Toggle(LyricControl.PinToBottom, "lyrics.pin-bottom", config.PinLyricsToBottom);
        Toggle(LyricControl.GameMenu, last.Width < 300 ? "lyrics.menu-short" : "lyrics.menu",
            config.ShowLyricsInGameMenu);
        Toggle(LyricControl.CutsceneLyrics, compact ? "cinematic.hide-cutscene-lyrics-short" : "cinematic.hide-cutscene-lyrics",
            config.HideLyricsDuringCutscenes);
        Toggle(LyricControl.CutsceneMusic, compact ? "cinematic.pause-cutscene-music-short" : "cinematic.pause-cutscene-music",
            config.PauseMusicDuringCutscenes);
        var note = new Rectangle(last.X, last.Bottom + 4, last.Width, 24);
        string noteKey = config.PauseMusicDuringCutscenes ? "cinematic.cutscene-music-hint" : "cinematic.cutscene-lyrics-hint";
        DrawLabel(b, T(noteKey), note, MutedInk, 0.76f, shrinkToFit: true);
    }
}
