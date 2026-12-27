using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private enum StyleControl { KeepLevel, FontSize, OutlineWidth, Glow, TextColor, GlowColor, OutlineColor }
    private const int StyleRowCount = (int)StyleControl.OutlineColor + 1;
    private const int ColorPickerRowCount = 4;

    private static readonly string[] ColorLabels = { "style.text-color", "style.glow-color", "style.outline-color" };
    private static readonly Color[] Presets =
    {
        Color.White, LyricStyle.Default.TextColor, new(255, 220, 90), LyricStyle.Default.GlowColor,
        new(255, 92, 100), new(255, 156, 205), new(186, 145, 255), new(106, 173, 255),
        new(112, 234, 242), new(129, 237, 161), LyricStyle.Default.OutlineColor, Color.Black
    };

    private readonly Rectangle[] glowChoices = new Rectangle[ModConfig.MaxGlow + 1];
    private readonly Rectangle[] colorButtons = new Rectangle[ColorLabels.Length];
    private readonly Rectangle[] presetButtons = new Rectangle[Presets.Length];
    private readonly Rectangle[] colorSliders = new Rectangle[3];
    private Rectangle styleStage;
    private Rectangle styleAction;
    private Rectangle keepLevelRow;
    private Rectangle fontSizeRow;
    private Rectangle outlineRow;
    private Rectangle glowLabel;
    private StyleControl styleFocus = StyleControl.FontSize;
    private StyleControl? editingColor;
    private int colorChannel;
    private string? colorInput;
    private bool replaceColorInput;
    private bool draggingColor;
    private LyricStyle draftStyle;

    public bool EditingColorValue => colorInput is not null;
    private LyricStyle PreviewStyle => draggingColor || EditingColorValue ? draftStyle : config.Style;

    private static Rectangle ColorField(Rectangle slider) => new(slider.Right + 4, slider.Y, 48, slider.Height);

    private void LayoutStyle()
    {
        Rectangle rows = SettingsRows(styleArea);
        styleAction = SettingsAction(styleArea, editingColor.HasValue ? 86 : 132);
        styleStage = new Rectangle(rows.X, rows.Y, rows.Width, 80);
        int top = styleStage.Bottom + 12;
        Rectangle Row(int i) => new(rows.X, top + i * SettingsRowStep, rows.Width, SettingsRowHeight);
        if (editingColor.HasValue)
        {
            int spacing = rows.Width < 320 ? 2 : 6;
            LayoutChoices(presetButtons, rows, presetButtons.Length, top, SettingsRowHeight, spacing);
            for (int i = 0; i < colorSliders.Length; i++)
                colorSliders[i] = new Rectangle(rows.X + 24, Row(i + 1).Y, rows.Width - 80, SettingsRowHeight);
            return;
        }

        keepLevelRow = Row((int)StyleControl.KeepLevel);
        fontSizeRow = Row((int)StyleControl.FontSize);
        outlineRow = Row((int)StyleControl.OutlineWidth);
        int levelsWidth = Math.Min(360, rows.Width - Math.Min(104, rows.Width / 3));
        glowLabel = new Rectangle(rows.X, Row((int)StyleControl.Glow).Y, rows.Width - levelsWidth - 6, SettingsRowHeight);
        var levels = new Rectangle(rows.Right - levelsWidth, glowLabel.Y, levelsWidth, SettingsRowHeight);
        LayoutChoices(glowChoices, levels, glowChoices.Length, levels.Y, SettingsRowHeight, rows.Width < 400 ? 2 : 4);
        for (int i = 0; i < colorButtons.Length; i++)
            colorButtons[i] = Row((int)StyleControl.TextColor + i);
    }

    private static (Rectangle Label, Rectangle Minus, Rectangle Value, Rectangle Plus) Stepper(Rectangle row)
    {
        int width = Math.Min(row.Height, row.Width / 7);
        int digits = Math.Min(84, row.Width / 4 + 8);
        var plus = new Rectangle(row.Right - width, row.Y, width, row.Height);
        var value = new Rectangle(plus.X - digits, row.Y, digits, row.Height);
        var minus = new Rectangle(value.X - width, row.Y, width, row.Height);
        return (new Rectangle(row.X, row.Y, minus.X - row.X - 2, row.Height), minus, value, plus);
    }

    private void ClickStyle(int x, int y)
    {
        if (editingColor.HasValue)
        {
            ClickColorPicker(x, y);
            return;
        }
        if (styleAction.Contains(x, y))
        {
            saveStyle(LyricStyle.Default with { KeepFloatingLyricsLevel = config.KeepFloatingLyricsLevel });
            styleFocus = StyleControl.Glow;
            return;
        }
        if (keepLevelRow.Contains(x, y))
        {
            styleFocus = StyleControl.KeepLevel;
            ToggleKeepLevel();
            return;
        }
        if (fontSizeRow.Contains(x, y) || outlineRow.Contains(x, y))
        {
            bool size = fontSizeRow.Contains(x, y);
            styleFocus = size ? StyleControl.FontSize : StyleControl.OutlineWidth;
            var row = Stepper(size ? fontSizeRow : outlineRow);
            if (row.Minus.Contains(x, y) || row.Plus.Contains(x, y))
                AdjustStyle(row.Plus.Contains(x, y) ? 1 : -1);
            return;
        }
        for (int i = 0; i < colorButtons.Length; i++)
        {
            if (colorButtons[i].Contains(x, y))
            {
                styleFocus = StyleControl.TextColor + i;
                OpenColorPicker();
                return;
            }
        }
        for (int level = 0; level < glowChoices.Length; level++)
        {
            if (glowChoices[level].Contains(x, y))
            {
                styleFocus = StyleControl.Glow;
                saveStyle(config.Style with { Glow = level });
                return;
            }
        }
    }

    private void ScrollStyle(int delta)
    {
        if (draggingColor || editingShortcut.HasValue)
            return;
        if (editingColor.HasValue)
        {
            for (int i = 0; i < colorSliders.Length; i++)
            {
                if (colorSliders[i].Contains(hover) || ColorField(colorSliders[i]).Contains(hover))
                {
                    FinishColorInput();
                    colorChannel = i;
                    AdjustColor(delta);
                    return;
                }
            }
            return;
        }

        StyleControl control;
        if (fontSizeRow.Contains(hover))
            control = StyleControl.FontSize;
        else if (outlineRow.Contains(hover))
            control = StyleControl.OutlineWidth;
        else if (hover.Y >= glowLabel.Top && hover.Y < glowLabel.Bottom)
            control = StyleControl.Glow;
        else
            return;
        FocusSettingsGroup(SettingsGroup.Style);
        styleFocus = control;
        AdjustStyle(delta);
    }

    private void ToggleKeepLevel() =>
        saveStyle(config.Style with { KeepFloatingLyricsLevel = !config.KeepFloatingLyricsLevel });

    private void AdjustStyle(int delta)
    {
        LyricStyle style = config.Style;
        saveStyle(styleFocus switch
        {
            StyleControl.FontSize => style with { FontSize = Math.Clamp(style.FontSize + delta, LyricStyle.MinFontSize, LyricStyle.MaxFontSize) },
            StyleControl.OutlineWidth => style with { OutlineWidth = Math.Clamp(style.OutlineWidth + delta, 0, LyricStyle.MaxOutlineWidth) },
            _ => style with { Glow = Math.Clamp(style.Glow + delta, 0, ModConfig.MaxGlow) }
        });
    }

    private bool HandleStyleKey(Keys key)
    {
        if (key is Keys.Up or Keys.Down)
        {
            int step = key == Keys.Up ? StyleRowCount - 1 : 1;
            styleFocus = (StyleControl)(((int)styleFocus + step) % StyleRowCount);
            return true;
        }
        if (styleFocus == StyleControl.KeepLevel && key is Keys.Enter or Keys.Space or Keys.Left or Keys.Right)
        {
            ToggleKeepLevel();
            return true;
        }
        if (key == Keys.Enter)
        {
            if (styleFocus >= StyleControl.TextColor)
                OpenColorPicker();
            else
                CloseSettings();
            return true;
        }
        if (styleFocus >= StyleControl.TextColor)
        {
            if (key is not (Keys.Left or Keys.Right))
                return false;
            int index = styleFocus - StyleControl.TextColor;
            styleFocus = StyleControl.TextColor + (index + (key == Keys.Left ? 2 : 1)) % 3;
            return true;
        }
        switch (key)
        {
            case Keys.Left: AdjustStyle(-1); return true;
            case Keys.Right: AdjustStyle(1); return true;
            default: return false;
        }
    }

    private void DrawStyle(SpriteBatch b)
    {
        if (editingColor.HasValue)
        {
            DrawColorPicker(b);
            return;
        }
        DrawSettingAction(b, styleAction, T(styleAction.Width < 90 ? "style.reset-short" : "style.reset"));
        LyricStyle style = config.Style;
        string keepLevelTitle = T(keepLevelRow.Width < 260 ? "style.keep-level-short" : "style.keep-level");
        DrawToggleRow(b, keepLevelRow, keepLevelTitle, style.KeepFloatingLyricsLevel, IsStyleFocused(StyleControl.KeepLevel));
        DrawStepper(b, fontSizeRow, StyleControl.FontSize, T("style.size"), style.FontSize.ToString());
        DrawStepper(b, outlineRow, StyleControl.OutlineWidth, T("style.outline"),
            style.OutlineWidth == 0 ? T("settings.off") : style.OutlineWidth.ToString());
        for (int i = 0; i < colorButtons.Length; i++)
        {
            Rectangle row = colorButtons[i];
            StyleControl control = StyleControl.TextColor + i;
            Color color = ColorFor(style, control);
            int width = Math.Min(156, row.Width / 2);
            var button = new Rectangle(row.Right - width, row.Y, width, row.Height);
            var label = new Rectangle(row.X, row.Y, button.X - row.X - 8, row.Height);
            bool focused = IsStyleFocused(control) || row.Contains(hover);
            DrawLabel(b, T(ColorLabels[i]), label, focused ? AccentHover : Ink, 0.88f, shrinkToFit: true);
            FillRounded(b, button, focused ? PlayingBackground : Surface, 8);
            var swatch = new Rectangle(button.X + 8, button.Center.Y - 10, 20, 20);
            DrawSwatch(b, swatch, color, false);
            var hex = new Rectangle(swatch.Right + 3, row.Y, button.Right - swatch.Right - 22, row.Height);
            DrawLabel(b, LyricStyle.Hex(color), hex, Ink, 0.82f, centered: true, shrinkToFit: true);
            var tip = new Vector2(button.Right - 9, button.Center.Y);
            DrawStroke(b, tip - new Vector2(4, 4), tip, MutedInk);
            DrawStroke(b, tip, tip + new Vector2(-4, 4), MutedInk);
        }

        DrawLabel(b, T("style.glow"), glowLabel, IsStyleFocused(StyleControl.Glow) ? AccentHover : Ink, 0.88f, shrinkToFit: true);
        for (int i = 0; i < glowChoices.Length; i++)
            DrawSettingChoice(b, glowChoices[i], i.ToString(), i == style.Glow);
    }

    private bool IsStyleFocused(StyleControl control) => settingsGroup == SettingsGroup.Style && styleFocus == control;

    private void DrawStepper(SpriteBatch b, Rectangle area, StyleControl control, string label, string value)
    {
        var row = Stepper(area);
        DrawLabel(b, label, row.Label, IsStyleFocused(control) ? AccentHover : Ink, 0.88f, shrinkToFit: true);
        DrawSettingChoice(b, row.Minus, "-", false);
        DrawLabel(b, value, row.Value, Ink, 0.9f, centered: true, shrinkToFit: true);
        DrawSettingChoice(b, row.Plus, "+", false);
    }

    private void OpenColorPicker()
    {
        editingColor = styleFocus;
        colorChannel = 0;
        SetSettingsScroll(0);
        RevealFocus();
    }

    private void CloseColorPicker(bool keepFollowingRows = false)
    {
        if (!editingColor.HasValue)
            return;
        FinishColorInput();
        FinishColorDrag();
        editingColor = null;
        // Keep the group clicked below the picker under the pointer when the style rows return.
        int restoredHeight = (StyleRowCount - ColorPickerRowCount) * SettingsRowStep;
        SetSettingsScroll(keepFollowingRows ? settingsScroll + restoredHeight : settingsScroll);
    }

    private static Color ColorFor(LyricStyle style, StyleControl control) => control switch
    {
        StyleControl.TextColor => style.TextColor,
        StyleControl.GlowColor => style.GlowColor,
        _ => style.OutlineColor
    };

    private LyricStyle WithColor(Color color) => editingColor switch
    {
        StyleControl.TextColor => config.Style with { TextColor = color },
        StyleControl.GlowColor => config.Style with { GlowColor = color },
        _ => config.Style with { OutlineColor = color }
    };

    private static int Channel(Color color, int channel) => channel switch
    {
        0 => color.R, 1 => color.G, _ => color.B
    };

    private static Color WithChannel(Color color, int channel, int value)
    {
        switch (channel)
        {
            case 0: color.R = (byte)value; break;
            case 1: color.G = (byte)value; break;
            case 2: color.B = (byte)value; break;
        }
        return color;
    }

    private void ClickColorPicker(int x, int y)
    {
        FinishColorInput();
        if (styleAction.Contains(x, y))
        {
            CloseColorPicker();
            RevealFocus();
            return;
        }
        for (int i = 0; i < presetButtons.Length; i++)
        {
            if (presetButtons[i].Contains(x, y))
            {
                saveStyle(WithColor(Presets[i]));
                return;
            }
        }
        for (int i = 0; i < colorSliders.Length; i++)
        {
            if (ColorField(colorSliders[i]).Contains(x, y))
            {
                BeginColorInput(i);
                return;
            }
            if (colorSliders[i].Contains(x, y))
            {
                colorChannel = i;
                draggingColor = true;
                PreviewColorAt(x);
                return;
            }
        }
    }

    private void PreviewColorAt(int x)
    {
        Color color = ColorFor(config.Style, styleFocus);
        int value = (int)Math.Round(FractionAt(colorSliders[colorChannel], x) * 255);
        draftStyle = WithColor(WithChannel(color, colorChannel, value));
    }

    private void FinishColorDrag()
    {
        if (!draggingColor)
            return;
        draggingColor = false;
        saveStyle(draftStyle);
    }

    private void AdjustColor(int delta)
    {
        Color color = ColorFor(config.Style, styleFocus);
        int value = Math.Clamp(Channel(color, colorChannel) + delta, 0, 255);
        saveStyle(WithColor(WithChannel(color, colorChannel, value)));
    }

    private void BeginColorInput(int channel)
    {
        colorChannel = channel;
        draftStyle = config.Style;
        colorInput = Channel(ColorFor(draftStyle, styleFocus), channel).ToString();
        replaceColorInput = true;
    }

    private void FinishColorInput(bool save = true)
    {
        if (!EditingColorValue)
            return;
        colorInput = null;
        if (save && draftStyle != config.Style)
            saveStyle(draftStyle);
    }

    // Stardew can consume number keys before they reach IClickableMenu.receiveKeyPress.
    public bool TryCaptureColorInput(SButton button)
    {
        if (colorInput is null || !button.TryGetKeyboard(out Keys key))
            return false;

        string digits = replaceColorInput ? string.Empty : colorInput;
        switch (key)
        {
            case Keys.Escape:
                FinishColorInput(save: false);
                return true;
            case Keys.Enter:
                FinishColorInput();
                return true;
            case Keys.Tab or Keys.Up or Keys.Down:
                FinishColorInput();
                BeginColorInput((colorChannel + (key == Keys.Up ? 2 : 1)) % 3);
                RevealFocus();
                return true;
            case Keys.Delete:
                digits = string.Empty;
                break;
            case Keys.Back:
                if (digits.Length > 0)
                    digits = digits[..^1];
                break;
            case >= Keys.D0 and <= Keys.D9:
            case >= Keys.NumPad0 and <= Keys.NumPad9:
                if (digits.Length == 3)
                    return true;
                int digit = key >= Keys.NumPad0 ? key - Keys.NumPad0 : key - Keys.D0;
                digits += (char)('0' + digit);
                break;
            default:
                return false;
        }

        replaceColorInput = false;
        colorInput = digits;
        if (digits.Length == 0)
        {
            draftStyle = config.Style;
            return true;
        }
        int value = Math.Min(255, int.Parse(digits));
        if (value == 255)
            colorInput = "255";
        draftStyle = WithColor(WithChannel(ColorFor(config.Style, styleFocus), colorChannel, value));
        return true;
    }

    private void HandleColorKey(Keys key)
    {
        // Focused fields are handled once by SMAPI's ButtonPressed event.
        if (EditingColorValue)
            return;
        if (key is Keys.Enter or Keys.Escape)
        {
            CloseColorPicker();
            return;
        }
        if (draggingColor)
            return;
        switch (key)
        {
            case Keys.Up: colorChannel = (colorChannel + 2) % 3; break;
            case Keys.Down or Keys.Tab: colorChannel = (colorChannel + 1) % 3; break;
            case Keys.Left: AdjustColor(-1); break;
            case Keys.Right: AdjustColor(1); break;
        }
    }

    private void DrawColorPicker(SpriteBatch b)
    {
        Color color = ColorFor(PreviewStyle, styleFocus);
        int side = Math.Min(22, styleAction.Height - 2);
        var swatch = new Rectangle(styleArea.X, styleAction.Center.Y - side / 2, side, side);
        DrawSwatch(b, swatch, color, false);
        var title = new Rectangle(swatch.Right + 6, styleAction.Y, styleAction.X - swatch.Right - 10, styleAction.Height);
        string label = LyricStyle.Hex(color);
        if (title.Width >= 137)
            label = $"{T(ColorLabels[styleFocus - StyleControl.TextColor])}  {label}";
        DrawLabel(b, label, title, Ink, 0.88f, shrinkToFit: true);
        DrawSettingChoice(b, styleAction, T("settings.done"), true);

        for (int i = 0; i < Presets.Length; i++)
            DrawSwatch(b, presetButtons[i], Presets[i], Presets[i] == color || presetButtons[i].Contains(hover));
        for (int i = 0; i < colorSliders.Length; i++)
        {
            Rectangle slider = colorSliders[i];
            Color ink = i == colorChannel ? AccentHover : MutedInk;
            int value = Channel(color, i);
            DrawLabel(b, "RGB"[i].ToString(), new Rectangle(styleStage.X, slider.Y, 20, slider.Height), ink, 0.86f);
            DrawColorField(b, ColorField(slider), i, value);

            int start = slider.X + 8;
            int width = slider.Width - 16;
            int y = slider.Center.Y;
            Fill(b, new Rectangle(start - 1, y - 6, width + 2, 12), Line);
            const int steps = 32;
            for (int j = 0; j < steps; j++)
            {
                int left = j * width / steps;
                int right = (j + 1) * width / steps;
                Fill(b, new Rectangle(start + left, y - 5, right - left, 10), WithChannel(color, i, 255 * j / (steps - 1)));
            }
            int x = start + (int)Math.Round(width * value / 255d);
            FillRounded(b, new Rectangle(x - 8, y - 8, 16, 16), ink, 8);
            FillRounded(b, new Rectangle(x - 6, y - 6, 12, 12), Color.White, 6);
        }
    }

    private void DrawColorField(SpriteBatch b, Rectangle field, int channel, int value)
    {
        bool editing = EditingColorValue && channel == colorChannel;
        if (editing && replaceColorInput)
        {
            FillRounded(b, field, Accent, 6);
            DrawLabel(b, colorInput!, field, Color.White, 0.82f, centered: true, shrinkToFit: true);
            return;
        }
        DrawSettingChoice(b, field, editing ? colorInput! : value.ToString(), selected: editing, focused: editing);
        if (editing && colorInput!.Length == 0)
            Fill(b, new Rectangle(field.Center.X, field.Y + 4, 2, field.Height - 8), AccentHover);
    }

    private void DrawSwatch(SpriteBatch b, Rectangle bounds, Color color, bool highlighted)
    {
        FillRounded(b, bounds, highlighted ? Accent : Line, 6);
        bounds.Inflate(-1, -1);
        if (highlighted)
        {
            FillRounded(b, bounds, Surface, 5);
            bounds.Inflate(-2, -2);
        }
        FillRounded(b, bounds, color, 4);
    }
}
