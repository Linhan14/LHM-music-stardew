using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private enum IdleControl { Enabled, PauseTime, Delay, Side }
    private const int IdleControlCount = (int)IdleControl.Side + 1;
    private const int IdleHintHeight = 24;
    private readonly Action<IdleSettings> saveIdle;
    private IdleControl idleFocus;
    private string? delayInput;
    private bool replaceDelay;
    private Rectangle idleArea, idleToggle, idlePauseTime, idleDelayRow, delayMinus, delayValue, delayPlus;
    private Rectangle playerLeft, playerRight;
    public bool EditingNumber => EditingColorValue || delayInput is not null;

    private void LayoutIdleSettings()
    {
        Rectangle rows = SettingsRows(idleArea);
        int end = rows.Right;
        idleToggle = new Rectangle(rows.X, rows.Top, rows.Width, SettingsRowHeight);
        idlePauseTime = new Rectangle(rows.X, idleToggle.Y + SettingsRowStep + IdleHintHeight, rows.Width, SettingsRowHeight);
        idleDelayRow = new Rectangle(rows.X, idlePauseTime.Y + SettingsRowStep + IdleHintHeight, rows.Width, SettingsRowHeight);
        int size = Math.Min(SettingsRowHeight, rows.Width / 7);
        delayPlus = new Rectangle(end - size, idleDelayRow.Top, size, SettingsRowHeight);
        int digits = Math.Min(76, rows.Width / 4);
        delayValue = new Rectangle(delayPlus.Left - digits - 4, idleDelayRow.Top, digits, SettingsRowHeight);
        delayMinus = new Rectangle(delayValue.Left - size - 4, idleDelayRow.Top, size, SettingsRowHeight);

        int width = Math.Min(134, (rows.Width - 8) * 3 / 10);
        int y = idleDelayRow.Y + SettingsRowStep;
        playerRight = new Rectangle(end - width, y, width, SettingsRowHeight);
        playerLeft = new Rectangle(playerRight.Left - width - 8, y, width, SettingsRowHeight);
    }

    private void BeginDelay()
    {
        idleFocus = IdleControl.Delay;
        delayInput = config.IdleDelaySeconds.ToString();
        replaceDelay = true;
    }

    private void FinishDelay(bool save = true)
    {
        if (save && int.TryParse(delayInput, out int seconds))
            SetDelay(seconds);
        delayInput = null;
    }

    private void SetDelay(int seconds) =>
        saveIdle(config.Idle with { DelaySeconds = Math.Clamp(seconds, 1, IdleSettings.MaxDelay) });

    private void AdjustIdleDelay(int delta)
    {
        FinishDelay();
        idleFocus = IdleControl.Delay;
        SetDelay(config.IdleDelaySeconds + delta);
    }

    private void ToggleIdleSetting(IdleControl control)
    {
        idleFocus = control;
        saveIdle(control == IdleControl.PauseTime
            ? config.Idle with { PauseTime = !config.PauseGameTimeWhenIdle }
            : config.Idle with { Enabled = !config.EnableIdleMode });
    }

    private void ClickIdleSettings(int x, int y)
    {
        if (delayValue.Contains(x, y))
        {
            if (delayInput is null)
                BeginDelay();
            return;
        }
        if (idleToggle.Contains(x, y))
            ToggleIdleSetting(IdleControl.Enabled);
        else if (idlePauseTime.Contains(x, y))
            ToggleIdleSetting(IdleControl.PauseTime);
        else if (delayMinus.Contains(x, y) || delayPlus.Contains(x, y))
            AdjustIdleDelay(delayMinus.Contains(x, y) ? -1 : 1);
        else if (playerLeft.Contains(x, y) || playerRight.Contains(x, y))
        {
            idleFocus = IdleControl.Side;
            saveIdle(config.Idle with { PlayerOnRight = playerRight.Contains(x, y) });
        }
    }

    public bool TryCaptureIdleInput(SButton button)
    {
        if (delayInput is null || !button.TryGetKeyboard(out Keys key))
            return false;
        if (key is Keys.Enter or Keys.Escape or Keys.Tab)
        {
            FinishDelay(save: key != Keys.Escape);
            if (key == Keys.Tab)
            {
                idleFocus = IdleControl.Side;
                RevealFocus();
            }
            return true;
        }
        string digits = replaceDelay ? "" : delayInput;
        if (key == Keys.Delete)
            digits = "";
        else if (key == Keys.Back)
            digits = digits.Length == 0 ? "" : digits[..^1];
        else if (key is >= Keys.D0 and <= Keys.D9 or >= Keys.NumPad0 and <= Keys.NumPad9)
        {
            if (digits.Length < 4)
                digits += (char)('0' + (key >= Keys.NumPad0 ? key - Keys.NumPad0 : key - Keys.D0));
        }
        else
            return false;
        replaceDelay = false;
        delayInput = digits;
        return true;
    }

    private bool HandleIdleKey(Keys key)
    {
        if (key is Keys.Up or Keys.Down)
        {
            int step = key == Keys.Up ? IdleControlCount - 1 : 1;
            idleFocus = (IdleControl)(((int)idleFocus + step) % IdleControlCount);
            return true;
        }
        if (key is not (Keys.Left or Keys.Right or Keys.Enter or Keys.Space))
            return false;
        switch (idleFocus)
        {
            case IdleControl.Enabled:
            case IdleControl.PauseTime:
                ToggleIdleSetting(idleFocus);
                break;
            case IdleControl.Delay:
                if (key is Keys.Left or Keys.Right)
                    AdjustIdleDelay(key == Keys.Left ? -1 : 1);
                else
                    BeginDelay();
                break;
            case IdleControl.Side:
                bool right = key is Keys.Left or Keys.Right ? key == Keys.Right : !config.IdlePlayerOnRight;
                saveIdle(config.Idle with { PlayerOnRight = right });
                break;
        }
        return true;
    }

    private void DrawIdleSettings(SpriteBatch b)
    {
        bool focused = settingsGroup == SettingsGroup.Idle;
        DrawToggleRow(b, idleToggle, T("idle.auto"), config.EnableIdleMode, focused && idleFocus == IdleControl.Enabled);
        string hint = idleToggle.Width >= 560 ? T("idle.hint") + " " + T("idle.wake") : T("idle.hint");
        DrawLabel(b, hint, new Rectangle(idleToggle.X, idleToggle.Bottom, idleToggle.Width, IdleHintHeight),
            MutedInk, 0.76f, shrinkToFit: true);
        string pauseLabel = T(idlePauseTime.Width < 230 ? "idle.pause-time-short" : "idle.pause-time");
        DrawToggleRow(b, idlePauseTime, pauseLabel, config.PauseGameTimeWhenIdle, focused && idleFocus == IdleControl.PauseTime);
        string pauseHint = T(idlePauseTime.Width < 360 ? "idle.pause-hint-short" : "idle.pause-hint");
        DrawLabel(b, pauseHint, new Rectangle(idlePauseTime.X, idlePauseTime.Bottom, idlePauseTime.Width, IdleHintHeight),
            MutedInk, 0.76f, shrinkToFit: true);
        var label = new Rectangle(idleDelayRow.X, idleDelayRow.Top, delayMinus.X - idleDelayRow.X - 8, SettingsRowHeight);
        DrawLabel(b, T("idle.delay"), label, focused && idleFocus == IdleControl.Delay ? AccentHover : Ink, 0.88f, shrinkToFit: true);
        DrawSettingChoice(b, delayMinus, "−", false);
        DrawSettingChoice(b, delayPlus, "+", false);
        string digits = delayInput is null ? config.IdleDelaySeconds.ToString() : delayInput + "|";
        DrawSettingChoice(b, delayValue, digits, delayInput is not null, focused && idleFocus == IdleControl.Delay);
        var position = new Rectangle(idleDelayRow.X, playerLeft.Top, playerLeft.X - idleDelayRow.X - 8, SettingsRowHeight);
        DrawLabel(b, T("idle.position"), position, focused && idleFocus == IdleControl.Side ? AccentHover : Ink, 0.88f, shrinkToFit: true);
        DrawPosition(b, playerLeft, false);
        DrawPosition(b, playerRight, true);

        var note = new Rectangle(idleDelayRow.X, playerRight.Bottom + 5, idleDelayRow.Width, 24);
        DrawLabel(b, T("idle.boundary"), note, MutedInk, 0.76f, shrinkToFit: true);
    }

    private void DrawPosition(SpriteBatch b, Rectangle area, bool right)
    {
        bool selected = right == config.IdlePlayerOnRight;
        DrawSettingChoice(b, area, T(right ? "idle.right" : "idle.left"), selected,
            showCheck: selected && area.Width >= 112);
        if (selected && settingsGroup == SettingsGroup.Idle && idleFocus == IdleControl.Side)
            Fill(b, new Rectangle(area.Center.X - 12, area.Bottom - 3, 24, 2), AccentHover);
    }
}
