using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private enum StyleControl { Glow, FontSize, OutlineWidth, TextColor, GlowColor, OutlineColor }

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
    private Rectangle fontSizeRow;
    private Rectangle outlineRow;
    private Rectangle glowLabel;
    private StyleControl styleFocus;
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
        Rectangle area = styleArea;
        bool stacked = area.Width < 272;
        int rows = stacked ? 5 : 4;
        int gap = area.Height < 210 ? 4 : 6;
        int height = Math.Clamp((area.Height - 60) / rows - gap, 18, 36);
        // Reserve room for all five picker rows so changing colors keeps the same preview scale.
        int controlsHeight = Math.Max(rows * (height + gap), 5 * (18 + gap));
        int stageHeight = Math.Clamp(area.Height - controlsHeight, 1, 155);
        if (editingColor.HasValue)
            height = Math.Clamp((area.Height - stageHeight) / 5 - gap, 18, 36);
        int step = height + gap;
        int actionWidth = Math.Min(editingColor.HasValue ? 74 : 110, area.Width / 3);
        styleAction = new Rectangle(area.Right - actionWidth, area.Top, actionWidth, height);
        styleStage = new Rectangle(area.Left, area.Top + step, area.Width, stageHeight);
        int top = styleStage.Bottom + gap;
        if (editingColor.HasValue)
        {
            int spacing = area.Width < 270 ? 2 : 4;
            LayoutChoices(presetButtons, area, presetButtons.Length, top, height, spacing);
            for (int i = 0; i < colorSliders.Length; i++)
                colorSliders[i] = new Rectangle(area.X + 20, top + (i + 1) * step, area.Width - 72, height);
            return;
        }

        int width = stacked ? area.Width : (area.Width - 14) / 2;
        fontSizeRow = new Rectangle(area.X, top, width, height);
        if (stacked)
            top += step;
        outlineRow = new Rectangle(area.Right - width, top, width, height);
        LayoutChoices(colorButtons, area, colorButtons.Length, top + step, height, gap);
        glowLabel = new Rectangle(area.X, top + 2 * step, Math.Min(52, area.Width / 5), height);
        var levels = new Rectangle(glowLabel.Right, glowLabel.Y, area.Right - glowLabel.Right, height);
        LayoutChoices(glowChoices, levels, glowChoices.Length, levels.Y, height, area.Width < 300 ? 2 : 4);
    }

    private static (Rectangle Label, Rectangle Minus, Rectangle Value, Rectangle Plus) Stepper(Rectangle row)
    {
        int width = Math.Min(row.Height, Math.Clamp(row.Width / 5, 20, 32));
        int digits = Math.Clamp(row.Width / 4, 32, 44);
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
            saveStyle(LyricStyle.Default);
            styleFocus = StyleControl.Glow;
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
            const int count = (int)StyleControl.OutlineColor + 1;
            styleFocus = (StyleControl)(((int)styleFocus + (key == Keys.Up ? count - 1 : 1)) % count);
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
            case Keys.Home: AdjustStyle(-LyricStyle.MaxFontSize); return true;
            case Keys.End: AdjustStyle(LyricStyle.MaxFontSize); return true;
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
        DrawGroupTitle(b, SettingsGroup.Style, styleArea, styleAction);
        DrawSettingChoice(b, styleAction, T(styleAction.Width < 90 ? "style.reset-short" : "style.reset"), false);
        LyricStyle style = config.Style;
        DrawStepper(b, fontSizeRow, StyleControl.FontSize, T("style.size"), style.FontSize.ToString());
        DrawStepper(b, outlineRow, StyleControl.OutlineWidth, T("style.outline"),
            style.OutlineWidth == 0 ? T("settings.off") : style.OutlineWidth.ToString());
        for (int i = 0; i < colorButtons.Length; i++)
        {
            Rectangle button = colorButtons[i];
            StyleControl control = StyleControl.TextColor + i;
            DrawSettingChoice(b, button, string.Empty, false, IsStyleFocused(control));
            int side = Math.Min(18, Math.Min(button.Height - 6, button.Width / 5));
            Rectangle swatch = new(button.X + 6, button.Center.Y - side / 2, side, side);
            DrawSwatch(b, swatch, ColorFor(style, control), false);
            var label = new Rectangle(swatch.Right + 2, button.Y, button.Right - swatch.Right - 6, button.Height);
            string key = control == StyleControl.OutlineColor && button.Width < 76 ? "style.outline-short" : ColorLabels[i];
            DrawLabel(b, T(key), label, Ink, 0.86f, centered: true, shrinkToFit: true);
        }

        DrawLabel(b, T("style.glow"), glowLabel, IsStyleFocused(StyleControl.Glow) ? AccentHover : MutedInk, 0.86f, shrinkToFit: true);
        for (int i = 0; i < glowChoices.Length; i++)
            DrawSettingChoice(b, glowChoices[i], i.ToString(), i == style.Glow);
    }

    private bool IsStyleFocused(StyleControl control) => settingsGroup == SettingsGroup.Style && styleFocus == control;

    private void DrawStepper(SpriteBatch b, Rectangle area, StyleControl control, string label, string value)
    {
        var row = Stepper(area);
        DrawLabel(b, label, row.Label, IsStyleFocused(control) ? AccentHover : MutedInk, 0.86f, shrinkToFit: true);
        DrawSettingChoice(b, row.Minus, "-", false);
        DrawLabel(b, value, row.Value, Ink, 0.9f, centered: true, shrinkToFit: true);
        DrawSettingChoice(b, row.Plus, "+", false);
    }

    private void OpenColorPicker()
    {
        editingColor = styleFocus;
        colorChannel = 0;
        LayoutStyle();
    }

    private void CloseColorPicker()
    {
        if (!editingColor.HasValue)
            return;
        FinishColorInput();
        FinishColorDrag();
        editingColor = null;
        LayoutStyle();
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
            case Keys.Home: AdjustColor(-255); break;
            case Keys.End: AdjustColor(255); break;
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
            DrawLabel(b, "RGB"[i].ToString(), new Rectangle(styleArea.X, slider.Y, 20, slider.Height), ink, 0.86f);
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
