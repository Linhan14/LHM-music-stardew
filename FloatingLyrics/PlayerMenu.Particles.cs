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
    private readonly Rectangle[] glowChoices = new Rectangle[ModConfig.MaxGlow + 1];
    private readonly Rectangle[] particleChoices = new Rectangle[ParticleLabels.Length];
    private Rectangle sampleStage;
    private Rectangle glowStrength;
    private Rectangle particleDescription;
    private Rectangle particlePreviewButton;
    private LyricRenderer.LyricVisual? sampleVisual;
    private int sampleWidth;
    private string? sampleText;
    private int particleFocus;
    private Season? previewSeason;
    private float previewElapsed;

    private void LayoutLyricSettings()
    {
        int actionWidth = Math.Min(156, particleArea.Width / 2);
        int height = settingsRowHeight;
        if (compactSettings)
        {
            int glowColumns = glowArea.Width >= 266 ? glowChoices.Length : 5;
            int particleColumns = particleArea.Width >= 310 ? particleChoices.Length : 3;
            int rows = particleColumns == particleChoices.Length ? 1 : 2;
            height = Math.Clamp((glowArea.Height - 36) / (rows + 1) - 5, 18, height);
            int stageHeight = Math.Clamp(glowArea.Height - (rows + 1) * (height + 5), 22, 132);
            sampleStage = new Rectangle(glowArea.X, glowArea.Y, glowArea.Width, stageHeight);
            glowStrength = new Rectangle(glowArea.X, sampleStage.Bottom + 5, glowArea.Width, height);
            particlePreviewButton = new Rectangle(particleArea.Right - actionWidth, glowStrength.Y, actionWidth, height);
            particleDescription = new Rectangle(particleArea.X, glowStrength.Y, particleArea.Width - actionWidth - 6, height);
            LayoutChoices(glowChoices, glowArea, glowColumns, glowStrength.Bottom + 5, height);
            LayoutChoices(particleChoices, particleArea, particleColumns, particlePreviewButton.Bottom + 5, height);
            return;
        }

        glowStrength = new Rectangle(glowArea.Right - actionWidth, glowArea.Y, actionWidth, height);
        sampleStage = new Rectangle(glowArea.X, glowStrength.Bottom + 6, glowArea.Width, glowArea.Height - 2 * height - 14);
        LayoutChoices(glowChoices, glowArea, glowChoices.Length, glowArea.Bottom - height, height);
        particlePreviewButton = new Rectangle(particleArea.Right - actionWidth, particleArea.Y, actionWidth, height);
        particleDescription = new Rectangle(particleArea.X, particlePreviewButton.Bottom + 2, particleArea.Width, 24);
        LayoutChoices(particleChoices, particleArea, particleChoices.Length, particleArea.Bottom - height, height);
    }

    private static void LayoutChoices(Rectangle[] choices, Rectangle area, int columns, int top, int buttonHeight)
    {
        const int gap = 4;
        for (int index = 0; index < choices.Length; index++)
        {
            int column = index % columns;
            int left = column * (area.Width + gap) / columns;
            int right = (column + 1) * (area.Width + gap) / columns - gap;
            choices[index] = new Rectangle(area.X + left, top + index / columns * (buttonHeight + gap), right - left, buttonHeight);
        }
    }

    private void ClickGlow(int x, int y)
    {
        for (int level = 0; level < glowChoices.Length; level++)
        {
            if (glowChoices[level].Contains(x, y))
            {
                saveGlow(level);
                return;
            }
        }
    }

    private bool HandleGlowKey(Keys key)
    {
        switch (key)
        {
            case Keys.Enter: CloseSettings(); return true;
            case Keys.Left: saveGlow(Math.Max(0, config.LyricGlow - 1)); return true;
            case Keys.Right: saveGlow(Math.Min(ModConfig.MaxGlow, config.LyricGlow + 1)); return true;
            case Keys.Home: saveGlow(0); return true;
            case Keys.End: saveGlow(ModConfig.MaxGlow); return true;
            default: return false;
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

    private void DrawGlow(SpriteBatch b)
    {
        string strength = translations.Get("glow.strength", new { level = config.LyricGlow }).ToString();
        DrawLabel(b, strength, glowStrength, MutedInk, 0.86f, centered: !compactSettings);
        for (int level = 0; level < glowChoices.Length; level++)
            DrawSettingChoice(b, glowChoices[level], level.ToString(), config.LyricGlow == level);
    }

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
        DrawLabel(b, label, interior, selected ? AccentHover : Ink, 0.89f, centered: true, shrinkToFit: true);
    }

    private void DrawSettingsSample(SpriteBatch b, Season? season)
    {
        FillRounded(b, sampleStage, SampleBackground, 10);
        float effectScale = Math.Min(1, Math.Min(sampleStage.Height / 155f, sampleStage.Width / 340f));
        int width = Math.Clamp(sampleStage.Width - (int)(2 * (16 + 60 * effectScale)), 1, 350);
        string example = T("glow.example");
        if (sampleVisual is null || sampleWidth != width || sampleText != example)
        {
            ReleaseSettingsPreview();
            TextMask mask = TextRasterizer.Render(example, width, TextRasterizer.LyricPixelSize);
            sampleVisual = new LyricRenderer.LyricVisual(b.GraphicsDevice, mask, 0);
            sampleWidth = width;
            sampleText = example;
        }

        var center = new Vector2(sampleStage.Center.X, sampleStage.Y + sampleStage.Height * 0.39f);
        float scale = Math.Min(1, sampleStage.Height / 67f);
        const float rotation = -0.075f;
        if (season is { } selected)
            sampleVisual.DrawDissolve(renderer, b, center, rotation, scale, 0, selected, previewElapsed, 1, config.LyricGlow, effectScale);
        else
            sampleVisual.Draw(b, center, rotation, 1, config.LyricGlow, scale);
    }

    private void ReleaseSettingsPreview()
    {
        sampleVisual?.Dispose();
        sampleVisual = null;
    }
}
