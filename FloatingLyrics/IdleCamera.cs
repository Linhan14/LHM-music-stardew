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
    private Game1? lightingOwner;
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
        if (lightingOwner is { } owner)
        {
            lightingOwner = null;
            owner.useUnscaledLighting = false;
        }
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

    private readonly record struct Frame(MapView View, float Zoom, RenderTarget2D Destination,
        RenderTarget2D Source, Rectangle Region);

    // target_screen is also the target to which the game returns after drawing its light map.
    // Substituting only the bound device target would lose the panorama at night.
    private static void BeginWorld(Game1 __instance, ref RenderTarget2D __1, out Frame? __state)
    {
        __state = null;
        if (active is not { } camera || __1 is null || __instance.takingMapScreenshot ||
            Context.ScreenId != 0 || !Context.IsWorldReady || Game1.currentLocation?.Map is not { } map)
            return;

        MapView normal = Game1.viewport;
        if (normal.Width < 1 || normal.Height < 1)
            return;
        try
        {
            // A single reusable target for the whole animation. Stay within a 64 MiB color buffer.
            float expansion = Math.Min(Expansion, MathF.Sqrt(16_777_216f / normal.Width / normal.Height));
            expansion = Math.Min(expansion, 8192f / Math.Max(normal.Width, normal.Height));
            if (expansion <= 1)
                return;
            int width = (int)MathF.Ceiling(normal.Width * expansion);
            int height = (int)MathF.Ceiling(normal.Height * expansion);
            GraphicsDevice device = __1.GraphicsDevice;
            if (camera.panorama is not { } buffer || buffer.Width != width || buffer.Height != height ||
                buffer.IsDisposed || buffer.GraphicsDevice != device)
            {
                camera.panorama?.Dispose();
                camera.panorama = buffer = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color,
                    DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            }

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
            if (!__instance.useUnscaledLighting)
            {
                camera.lightingOwner = __instance;
                __instance.useUnscaledLighting = true;
            }
            device.SetRenderTarget(buffer);
            __state = new Frame(normal, __instance.zoomModifier, __1, buffer, new Rectangle(0, 0, view.Width, view.Height));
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
    private static void EndWorld(Game1 __instance, Frame? __state, Exception? __exception)
    {
        if (__state is not { } frame)
            return;
        Game1.viewport = frame.View;
        __instance.zoomModifier = frame.Zoom;
        frame.Destination.GraphicsDevice.SetRenderTarget(frame.Destination);
        if (__exception is not null)
            return;

        SpriteBatch batch = Game1.spriteBatch;
        batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp);
        batch.Draw(frame.Source, frame.Destination.Bounds, frame.Region, Color.White);
        batch.End();
    }
}
