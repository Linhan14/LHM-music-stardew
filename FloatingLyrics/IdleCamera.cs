using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using MapView = xTile.Dimensions.Rectangle;

namespace FloatingLyrics;

/// <summary>Render a larger piece of the live map without moving the gameplay camera or changing Options.</summary>
internal sealed class IdleCamera : IDisposable
{
    private const float Expansion = 1.36f;
    private static IdleCamera? active;
    private readonly Harmony? harmony;
    private readonly Action<string> warn;
    private RenderTarget2D? panorama;
    private RenderTarget2D? panoramaLightmap;
    private float progress;
    private bool playerOnRight;
    private bool framed;
    private bool unavailable;
    public bool LyricsOnLeft { get; private set; }

    public IdleCamera(string id, Action<string> warn)
    {
        this.warn = warn;
        try
        {
            harmony = new Harmony(id);
            harmony.Patch(AccessTools.Method(typeof(Game1), nameof(Game1.DrawWorld)),
                prefix: new HarmonyMethod(typeof(IdleCamera), nameof(BeginWorld)),
                finalizer: new HarmonyMethod(typeof(IdleCamera), nameof(EndWorld)));
        }
        catch (Exception error)
        {
            Disable(error);
        }
    }

    public void SetView(float amount, bool onRight)
    {
        if (active != this)
            LyricsOnLeft = onRight;
        if (unavailable || amount <= 0)
        {
            Reset();
            return;
        }
        progress = amount;
        playerOnRight = onRight;
        active = this;
    }

    public void Reset()
    {
        framed = false;
        if (active == this)
            active = null;
        panorama?.Dispose();
        panorama = null;
        panoramaLightmap?.Dispose();
        panoramaLightmap = null;
    }

    private void Disable(Exception error)
    {
        unavailable = true;
        Reset();
        warn($"Idle camera unavailable ({error.GetType().Name}). Keeping the normal view for scrolling lyrics.");
    }

    public void Dispose()
    {
        Reset();
        harmony?.Unpatch(AccessTools.Method(typeof(Game1), nameof(Game1.DrawWorld)), HarmonyPatchType.All, harmony.Id);
    }

    internal static MapView FrameView(MapView normal, Rectangle map, Point feet,
        bool onRight, float amount, float expansion)
    {
        if (amount <= 0)
            return normal;
        int fullWidth = (int)MathF.Ceiling(normal.Width * expansion);
        int fullHeight = (int)MathF.Ceiling(normal.Height * expansion);
        int width = Blend(normal.Width, fullWidth);
        int height = Blend(normal.Height, fullHeight);
        int desiredX = Blend(normal.X, feet.X - fullWidth * (onRight ? 0.69f : 0.31f));
        int desiredY = Blend(normal.Y, feet.Y - 48 - fullHeight * 0.5f);
        // During a pan the view can cross from narrower to wider than the room (or vice versa).
        int x = Math.Clamp(desiredX, Math.Min(map.Left, map.Right - width), Math.Max(map.Left, map.Right - width));
        int y = Math.Clamp(desiredY, Math.Min(map.Top, map.Bottom - height), Math.Max(map.Top, map.Bottom - height));
        return new MapView(x, y, width, height);

        int Blend(int start, float end) => (int)MathF.Round(MathHelper.Lerp(start, end, amount));
    }

    private static RenderTarget2D GetTarget(ref RenderTarget2D? target, GraphicsDevice device, int width, int height)
    {
        if (target is null || target.IsDisposed || target.GraphicsDevice != device ||
            target.Width != width || target.Height != height)
        {
            target?.Dispose();
            target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color,
                DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        }
        return target;
    }

    private RenderTarget2D? GetPanoramaLightmap(RenderTarget2D buffer, RenderTarget2D? original)
    {
        if (!Game1.drawLighting || original is null)
            return null;

        // Match the game's lightmap scale and one-tile margin, but cover the entire pullback.
        // The original dimensions also cover the screen-space lights when unscaled lighting is active.
        int scale = Math.Max(1, Game1.options.lightingQuality / 2);
        int width = Math.Max(original.Width, (buffer.Width + Game1.tileSize) / scale);
        int height = Math.Max(original.Height, (buffer.Height + Game1.tileSize) / scale);
        if (width == original.Width && height == original.Height)
            return null;
        return GetTarget(ref panoramaLightmap, buffer.GraphicsDevice, width, height);
    }

    private readonly record struct Frame(MapView View, float Zoom, RenderTarget2D? Destination,
        RenderTarget2D Source, Rectangle Region, MapleBackdrop? Backdrop = null, RenderTarget2D? OriginalLightmap = null);

    // Harmony binds __1 to target_screen and ____lightmap to Game1._lightmap.
    // DrawLighting switches between both targets before DrawLightmapOnScreen composites them.
    private static void BeginWorld(Game1 __instance, ref RenderTarget2D? __1, ref RenderTarget2D? ____lightmap,
        out Frame? __state)
    {
        __state = null;
        // A normal 100% zoom draw can go straight to the back buffer (__1 == null).
        // Capture only the world, before the game starts its HUD and menu passes.
        if (!__instance.takingMapScreenshot && Game1.activeClickableMenu is PlayerMenu { LoginBackdrop: { } backdrop })
        {
            if (backdrop.Begin(Game1.spriteBatch.GraphicsDevice, __1) is { } scene)
            {
                __state = new Frame(Game1.viewport, __instance.zoomModifier, __1, scene, scene.Bounds, backdrop);
                __1 = scene;
            }
            return;
        }
        if (active is not { } camera || __1 is null || __instance.takingMapScreenshot ||
            Context.ScreenId != 0 || !Context.IsWorldReady || Game1.currentLocation?.Map is not { } map)
            return;

        MapView normal = Game1.viewport;
        if (normal.Width < 1 || normal.Height < 1)
            return;
        try
        {
            // Size both targets once for the full animation. Keep the world color buffer within 64 MiB.
            float expansion = Math.Min(Expansion, MathF.Sqrt(16_777_216f / normal.Width / normal.Height));
            expansion = Math.Min(expansion, 8192f / Math.Max(normal.Width, normal.Height));
            if (expansion <= 1)
                return;
            int width = (int)MathF.Ceiling(normal.Width * expansion);
            int height = (int)MathF.Ceiling(normal.Height * expansion);
            GraphicsDevice device = __1.GraphicsDevice;
            RenderTarget2D buffer = GetTarget(ref camera.panorama, device, width, height);
            RenderTarget2D? lighting = camera.GetPanoramaLightmap(buffer, ____lightmap);

            Rectangle bounds = Game1.viewportClampArea == Rectangle.Empty
                ? new Rectangle(0, 0, map.DisplayWidth, map.DisplayHeight) : Game1.viewportClampArea;
            Point feet = Game1.player.StandingPixel;
            MapView view = FrameView(normal, bounds, feet, camera.playerOnRight, camera.progress, expansion);
            // At a map boundary choose the open side once. Keep it fixed while the player wakes.
            if (!camera.framed && camera.progress == 1)
            {
                int offset = feet.X - view.X - view.Width / 2;
                camera.LyricsOnLeft = Math.Abs(offset) <= 1 ? camera.playerOnRight : offset > 0;
                camera.framed = true;
            }
            device.SetRenderTarget(buffer);
            __state = new Frame(normal, __instance.zoomModifier, __1, buffer, new Rectangle(0, 0, view.Width, view.Height),
                OriginalLightmap: lighting is null ? null : ____lightmap);
            if (lighting is not null)
                ____lightmap = lighting;
            __1 = buffer;
            Game1.viewport = view;
            __instance.zoomModifier *= normal.Width / (float)view.Width;
        }
        catch (Exception error)
        {
            camera.Disable(error);
        }
    }

    // A finalizer restores the game even if a location or another mod throws during drawing.
    private static void EndWorld(Game1 __instance, ref RenderTarget2D? ____lightmap, Frame? __state, Exception? __exception)
    {
        if (__state is not { } frame)
            return;
        if (frame.Backdrop is null)
        {
            if (frame.OriginalLightmap is { } original)
                ____lightmap = original;
            Game1.viewport = frame.View;
            __instance.zoomModifier = frame.Zoom;
        }
        GraphicsDevice device = frame.Source.GraphicsDevice;
        Texture2D image = frame.Source;
        SpriteBatch batch = Game1.spriteBatch;
        try
        {
            if (__exception is null && frame.Backdrop is not null)
                image = frame.Backdrop.Blur(batch, frame.Source);
        }
        finally
        {
            device.SetRenderTarget(frame.Destination);
        }
        if (__exception is not null)
            return;

        batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp);
        batch.Draw(image, device.Viewport.Bounds, frame.Backdrop is null ? frame.Region : image.Bounds, Color.White);
        batch.End();
        if (frame.Backdrop is { Sharpness: > 0 } login && image != frame.Source)
        {
            // Fade the full-resolution world back in as the woodwork settles.
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp);
            batch.Draw(frame.Source, device.Viewport.Bounds, Color.White * login.Sharpness);
            batch.End();
        }
    }
}
