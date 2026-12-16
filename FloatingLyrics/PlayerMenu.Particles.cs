using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;

namespace FloatingLyrics;

internal sealed partial class PlayerMenu
{
    private static readonly string[] ParticleLabels = { "particles.default", "particles.spring", "particles.summer", "particles.fall", "particles.winter" };
    private static readonly string[] ParticleDescriptions = { "particles.follow-season", "particles.petals", "particles.green-leaves", "particles.red-leaves", "particles.butterflies" };
    private static readonly Color SampleBackground = new(44, 48, 68);
    private readonly LyricRenderer renderer;
    private readonly Action<LyricParticleStyle> saveParticleStyle;
    private readonly Rectangle[] particleChoices = new Rectangle[ParticleLabels.Length];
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

    private void LayoutParticles()
    {
        int actionWidth = Math.Min(156, particleArea.Width / 2);
        int height = settingsRowHeight;
        if (compactSettings)
        {
            int particleColumns = particleArea.Width >= 310 ? particleChoices.Length : 3;
            int rows = particleColumns == particleChoices.Length ? 1 : 2;
            height = Math.Clamp((particleArea.Height - 36) / (rows + 1) - 5, 18, height);
            int stageHeight = Math.Clamp(particleArea.Height - (rows + 1) * (height + 5), 22, 132);
            particleStage = new Rectangle(particleArea.X, particleArea.Y, particleArea.Width, stageHeight);
            particlePreviewButton = new Rectangle(particleArea.Right - actionWidth, particleStage.Bottom + 5, actionWidth, height);
            particleDescription = new Rectangle(particleArea.X, particlePreviewButton.Y, particleArea.Width - actionWidth - 6, height);
            LayoutChoices(particleChoices, particleArea, particleColumns, particlePreviewButton.Bottom + 5, height);
            return;
        }

        particlePreviewButton = new Rectangle(particleArea.Right - actionWidth, particleArea.Y, actionWidth, height);
        particleDescription = new Rectangle(particleArea.X, particlePreviewButton.Bottom + 2, particleArea.Width, 24);
        LayoutChoices(particleChoices, particleArea, particleChoices.Length, particleArea.Bottom - height, height);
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
                particleFocus = index;
                saveParticleStyle((LyricParticleStyle)index);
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
            case Keys.Enter: saveParticleStyle((LyricParticleStyle)particleFocus); return true;
            default: return false;
        }
    }

    private void StartParticlePreview()
    {
        if (config.AnimateLyrics)
        {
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
        for (int index = 0; index < particleChoices.Length; index++)
            DrawSettingChoice(b, particleChoices[index], T(ParticleLabels[index]), index == style,
                settingsGroup == SettingsGroup.Particles && index == particleFocus,
                showCheck: index == style && particleChoices[index].Width >= 74);

        DrawLabel(b, T(config.AnimateLyrics ? ParticleDescriptions[style] : "particles.animation-disabled"),
            particleDescription, MutedInk, 0.88f, shrinkToFit: true);
        DrawButton(b, particlePreviewButton, T("particles.preview"), config.AnimateLyrics, primary: true);
    }

    private void DrawSettingChoice(SpriteBatch b, Rectangle button, string label, bool selected, bool focused = false, bool showCheck = false)
    {
        FillRounded(b, button, focused || selected ? Accent : RowLine, 8);
        Rectangle interior = button;
        int inset = focused && !selected ? 2 : 1;
        interior.Inflate(-inset, -inset);
        FillRounded(b, interior, selected ? PlayingBackground : button.Contains(hover) ? HoverBackground : Surface, 7);
        if (showCheck)
        {
            Vector2 check = new(button.Right - 16, button.Center.Y + 2);
            DrawStroke(b, check + new Vector2(-4, -3), check, AccentHover);
            DrawStroke(b, check, check + new Vector2(6, -6), AccentHover);
            interior.Width -= 16;
        }
        float scale = Math.Clamp(button.Height / 28f, 0.65f, 0.89f);
        DrawLabel(b, label, interior, selected ? AccentHover : Ink, scale, centered: true, shrinkToFit: true);
    }

    private void DrawSettingsSample(SpriteBatch b, Season? season)
    {
        Rectangle stage = compactSettings && settingsGroup == SettingsGroup.Particles ? particleStage : styleStage;
        FillRounded(b, stage, SampleBackground, 10);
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

        var center = new Vector2(stage.Center.X, stage.Y + stage.Height * (season.HasValue ? 0.39f : 0.5f));
        float effectScale = Math.Min(1, Math.Min(stage.Height / 155f, stage.Width / 340f));
        float rotation = season.HasValue ? -0.075f : 0;
        float margin = season.HasValue ? 100 * effectScale : 8;
        float scale = Math.Clamp(Math.Min((stage.Width - margin) / sampleVisual.Size.X,
            (stage.Height - 4) / (sampleVisual.Size.Y + sampleVisual.Size.X * Math.Abs(rotation))), 0, 1);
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
