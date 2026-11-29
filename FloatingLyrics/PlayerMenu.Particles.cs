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

    private void LayoutSettings()
    {
        const int gap = 6;
        int buttonHeight = pageBody.Height < 224 ? 33 : 37;
        int glowColumns = Math.Clamp((pageBody.Width + gap) / (34 + gap), 1, glowChoices.Length);
        int particleColumns = Math.Clamp((pageBody.Width + gap) / (61 + gap), 1, particleChoices.Length);
        int glowRows = (glowChoices.Length + glowColumns - 1) / glowColumns;
        int particleRows = (particleChoices.Length + particleColumns - 1) / particleColumns;
        int lowerHeight = Math.Max(32 + glowRows * (buttonHeight + gap), 9 + (particleRows + 1) * (buttonHeight + gap));
        int stageHeight = Math.Clamp(pageBody.Height - lowerHeight - 8, 26, 132);
        sampleStage = new Rectangle(pageBody.X, pageBody.Y, pageBody.Width, stageHeight);
        glowStrength = new Rectangle(pageBody.X, sampleStage.Bottom + 8, pageBody.Width, 24);
        LayoutChoices(glowChoices, glowColumns, 41, glowStrength.Bottom + 3, buttonHeight, gap);
        LayoutChoices(particleChoices, particleColumns, 82, sampleStage.Bottom + 10, buttonHeight, gap);

        int actionWidth = Math.Min(144, pageBody.Width / 2);
        int actionY = particleChoices[^1].Bottom + 8;
        particlePreviewButton = new Rectangle(pageBody.Right - actionWidth, actionY, actionWidth, buttonHeight);
        particleDescription = new Rectangle(pageBody.X, actionY, pageBody.Width - actionWidth - 8, buttonHeight);
    }

    private void LayoutChoices(Rectangle[] choices, int columns, int maxWidth, int top, int buttonHeight, int gap)
    {
        int buttonWidth = Math.Min(maxWidth, (pageBody.Width - (columns - 1) * gap) / columns);
        for (int index = 0; index < choices.Length; index++)
        {
            choices[index] = new Rectangle(pageBody.X + index % columns * (buttonWidth + gap),
                top + index / columns * (buttonHeight + gap), buttonWidth, buttonHeight);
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
            case Keys.Enter: SelectPage(browsePage); return true;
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
        DrawLabel(b, T("nav.glow"), pageTitle, Ink, 1.18f);
        DrawSettingsSample(b, null);
        string strength = translations.Get("glow.strength", new { level = config.LyricGlow }).ToString();
        DrawLabel(b, strength, glowStrength, Ink, 0.91f);
        for (int level = 0; level < glowChoices.Length; level++)
            DrawSettingChoice(b, glowChoices[level], level.ToString(), config.LyricGlow == level);
    }

    private void DrawParticles(SpriteBatch b)
    {
        DrawLabel(b, T("nav.particles"), pageTitle, Ink, 1.18f);
        DrawSettingsSample(b, previewSeason);

        int style = (int)config.ParticleStyle;
        for (int index = 0; index < particleChoices.Length; index++)
            DrawSettingChoice(b, particleChoices[index], T(ParticleLabels[index]), index == style, index == particleFocus,
                showCheck: index == style && particleChoices[index].Width >= 74);

        DrawLabel(b, T(config.AnimateLyrics ? ParticleDescriptions[style] : "particles.animation-disabled"),
            particleDescription, MutedInk, 0.88f);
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
        DrawLabel(b, label, interior, selected ? AccentHover : Ink, 0.89f, centered: true);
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
