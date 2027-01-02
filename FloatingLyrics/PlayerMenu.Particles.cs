using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private static readonly (string Label, string Description)[] ParticleOptions =
    {
        ("particles.default", "particles.follow-season"),
        ("particles.spring", "particles.petals"),
        ("particles.summer", "particles.green-leaves"),
        ("particles.fall", "particles.red-leaves"),
        ("particles.winter", "particles.butterflies"),
        ("particles.none", "particles.no-dissolve")
    };
    private const int ParticleInlineWidth = 768;
    private const int ParticleButtonRowWidth = 552;
    private const int ParticleGap = 8;
    private static readonly Color SampleBackground = new(44, 48, 68);
    private readonly LyricRenderer renderer;
    private readonly Action<LyricParticleStyle> saveParticleStyle;
    private readonly Rectangle[] particleChoices = new Rectangle[ParticleOptions.Length];
    private Rectangle particleStage;
    private Rectangle particleDescription;
    private Rectangle particlePreviewButton;
    private LyricRenderer.LyricVisual? sampleVisual;
    private int sampleFontSize;
    private int sampleOutlineWidth;
    private string? sampleText;
    private int particleFocus;
    private Season? previewSeason;
    private float previewElapsed;

    private static int ParticleColumns(int width) =>
        width >= ParticleButtonRowWidth + 32 ? ParticleOptions.Length : width >= 306 ? 3 : 2;

    private static int ParticleControlsHeight(int width)
    {
        int extraRows = (ParticleOptions.Length - 1) / ParticleColumns(width);
        return (width >= ParticleInlineWidth ? 0 : 32) + SettingsRowHeight + extraRows * (SettingsRowHeight + ParticleGap);
    }

    private void LayoutParticles()
    {
        Rectangle rows = SettingsRows(particleArea);
        particlePreviewButton = SettingsAction(particleArea, 132);
        int columns = ParticleColumns(particleArea.Width);
        int inset = particleArea.Width >= ParticleInlineWidth ? rows.Width - ParticleButtonRowWidth : 0;
        int top = rows.Y + (inset == 0 ? 32 : 0);
        particleDescription = new Rectangle(rows.X, rows.Y, inset == 0 ? rows.Width : inset - 8,
            inset == 0 ? 24 : SettingsRowHeight);
        // The last option needs room for the full Chinese label on a single row.
        int extraWidth = columns == particleChoices.Length ? 26 : 0;
        var choices = new Rectangle(rows.X + inset, top, rows.Width - inset - extraWidth, SettingsRowHeight);
        LayoutChoices(particleChoices, choices, columns, top, SettingsRowHeight, ParticleGap);
        particleChoices[^1].Width += extraWidth;
        particleStage = new Rectangle(rows.X, particleChoices[^1].Bottom + 12, rows.Width, 92);
    }

    private static void LayoutChoices(Rectangle[] choices, Rectangle area, int columns, int top, int buttonHeight, int gap = 4)
    {
        for (int index = 0; index < choices.Length; index++)
        {
            int column = index % columns;
            int left = column * (area.Width + gap) / columns;
            int right = (column + 1) * (area.Width + gap) / columns - gap;
            choices[index] = new Rectangle(area.X + left, top + index / columns * (buttonHeight + gap), right - left, buttonHeight);
        }
    }

    private void ClickParticles(int x, int y)
    {
        if (particlePreviewButton.Contains(x, y))
        {
            StartParticlePreview();
            return;
        }

        for (int index = 0; index < particleChoices.Length; index++)
        {
            if (particleChoices[index].Contains(x, y))
            {
                SelectParticleStyle(index);
                return;
            }
        }
    }

    private bool HandleParticleKey(Keys key)
    {
        switch (key)
        {
            case Keys.Left or Keys.Up: particleFocus = Math.Max(0, particleFocus - 1); return true;
            case Keys.Right or Keys.Down: particleFocus = Math.Min(particleChoices.Length - 1, particleFocus + 1); return true;
            case Keys.Enter: SelectParticleStyle(particleFocus); return true;
            default: return false;
        }
    }

    private void SelectParticleStyle(int index)
    {
        particleFocus = index;
        if (index != (int)config.ParticleStyle)
            EndParticlePreview();
        saveParticleStyle((LyricParticleStyle)index);
    }

    private void StartParticlePreview()
    {
        if (config.DissolveLyrics)
        {
            RevealSetting(particleArea.Height <= settingsView.Height - 8 ? particleArea : particleStage);
            previewSeason = config.ResolveParticleSeason(Game1.Date.Season);
            previewElapsed = 0;
        }
    }

    private void AdvanceParticlePreview(GameTime time)
    {
        if (!previewSeason.HasValue)
            return;

        previewElapsed += (float)time.ElapsedGameTime.TotalMilliseconds;
        if (previewElapsed >= LyricTransition.DissolveMs)
            EndParticlePreview();
    }

    private void EndParticlePreview() => previewSeason = null;

    private void DrawParticles(SpriteBatch b)
    {
        int style = (int)config.ParticleStyle;
        int checkWidth = config.ParticleStyle == LyricParticleStyle.None ? 116 : 92;
        for (int index = 0; index < particleChoices.Length; index++)
            DrawSettingChoice(b, particleChoices[index], T(ParticleOptions[index].Label), index == style,
                settingsGroup == SettingsGroup.Particles && index == particleFocus,
                showCheck: index == style && particleChoices[index].Width >= checkWidth);

        DrawLabel(b, T(config.AnimateLyrics ? ParticleOptions[style].Description : "particles.animation-disabled"),
            particleDescription, Ink, 0.84f, shrinkToFit: true);
        DrawSettingAction(b, particlePreviewButton, T("particles.preview"), config.DissolveLyrics);
    }

    private void DrawSettingChoice(SpriteBatch b, Rectangle button, string label, bool selected, bool focused = false, bool showCheck = false)
    {
        Rectangle interior;
        Color ink = selected ? AccentHover : Ink;
        if (gardenMode)
        {
            KeyFinish finish = selected ? KeyFinish.Jade : focused ? KeyFinish.Brass : KeyFinish.Maple;
            interior = DrawWoodKey(b, button, finish, button.Contains(hover));
            ink = selected ? Cream : Ink;
        }
        else
        {
            FillRounded(b, button, focused || selected ? Accent : RowLine, 8);
            interior = button;
            int inset = focused && !selected ? 2 : 1;
            interior.Inflate(-inset, -inset);
            FillRounded(b, interior, selected ? PlayingBackground : button.Contains(hover) ? HoverBackground : Surface, 7);
        }
        if (showCheck)
        {
            Vector2 check = new(button.Right - 16, button.Center.Y + 2);
            DrawStroke(b, check + new Vector2(-4, -3), check, gardenMode ? ink : AccentHover);
            DrawStroke(b, check, check + new Vector2(6, -6), gardenMode ? ink : AccentHover);
            interior.Width -= 16;
        }
        float scale = Math.Clamp(button.Height / 28f, 0.65f, 0.89f);
        DrawLabel(b, label, interior, ink, scale, centered: true, shrinkToFit: true);
    }

    private void DrawSettingsSample(SpriteBatch b, Rectangle stage, Season? season)
    {
        LyricStyle style = PreviewStyle;
        string example = T("style.example");
        if (sampleVisual is null || sampleFontSize != style.FontSize || sampleOutlineWidth != style.OutlineWidth || sampleText != example)
        {
            ReleaseSettingsPreview();
            TextMask mask = TextRasterizer.Render(example, 500, style.FontSize);
            sampleVisual = new LyricRenderer.LyricVisual(b.GraphicsDevice, mask, 0, style.OutlineWidth);
            sampleFontSize = style.FontSize;
            sampleOutlineWidth = style.OutlineWidth;
            sampleText = example;
        }

        float rotation = season.HasValue ? -0.075f : 0;
        float heightScale = (stage.Height - 4) / (sampleVisual.Size.Y + sampleVisual.Size.X * Math.Abs(rotation));
        if (stage == styleStage)
        {
            // Use the font's line height and the existing gutters so the size buttons stay put.
            int lineHeight = (int)sampleVisual.Size.Y - 2 * TextMask.Padding;
            stage.Inflate(0, Math.Clamp((lineHeight - stage.Height + 1) / 2, 0, 8));
            heightScale = stage.Height / (float)lineHeight;
        }
        FillRounded(b, stage, SampleBackground, 10);
        var center = new Vector2(stage.Center.X, stage.Y + stage.Height * (season.HasValue ? 0.39f : 0.5f));
        float effectScale = Math.Min(1, Math.Min(stage.Height / 155f, stage.Width / 340f));
        float margin = season.HasValue ? 100 * effectScale : 8;
        float scale = Math.Clamp(Math.Min((stage.Width - margin) / sampleVisual.Size.X, heightScale), 0, 1);
        if (season is { } selected)
            sampleVisual.DrawDissolve(renderer, b, center, rotation, scale, 0, selected, previewElapsed, 1, style, effectScale);
        else
            sampleVisual.Draw(b, center, rotation, 1, style, scale);
    }

    private void ReleaseSettingsPreview()
    {
        sampleVisual?.Dispose();
        sampleVisual = null;
    }
}
