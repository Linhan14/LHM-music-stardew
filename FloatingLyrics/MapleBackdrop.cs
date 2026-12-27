using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace FloatingLyrics;

/// <summary>Softens the live game world behind the platform picker without a CPU readback.</summary>
internal sealed class MapleBackdrop : IDisposable
{
    private readonly Action<string> warn;
    private RenderTarget2D? world;
    private RenderTarget2D? half;
    private RenderTarget2D? quarter;
    private RenderTarget2D? eighth;
    private bool unavailable;
    public float Sharpness { get; set; }

    public MapleBackdrop(Action<string> warn) => this.warn = warn;

    public RenderTarget2D? Begin(GraphicsDevice device, RenderTarget2D? destination)
    {
        if (unavailable)
            return null;
        int width = destination?.Width ?? device.Viewport.Width;
        int height = destination?.Height ?? device.Viewport.Height;
        if (width <= 0 || height <= 0)
            return null;
        try
        {
            if (world is null || world.IsDisposed || world.GraphicsDevice != device ||
                world.Width != width || world.Height != height)
            {
                Dispose();
                // The game switches away from the world target to draw its light map.
                world = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color,
                    DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
                half = Level(2);
                quarter = Level(4);
                eighth = Level(8);
            }
            device.SetRenderTarget(world);
            return world;
        }
        catch (Exception error)
        {
            device.SetRenderTarget(destination);
            Dispose();
            Disable(error);
            return null;
        }

        RenderTarget2D Level(int divisor) =>
            new(device, (width + divisor - 1) / divisor, (height + divisor - 1) / divisor);
    }

    public Texture2D Blur(SpriteBatch batch, RenderTarget2D source)
    {
        // Each downsample averages exactly 2x2 pixels. Clamp the last sample on odd
        // sizes instead of changing the sampling stride across a tiled game map.
        if (half is null || quarter is null || eighth is null)
            return source;
        try
        {
            Blit(source, half, .5f);
            Blit(half, quarter, .5f);
            Blit(quarter, eighth, .5f);
            Blit(eighth, quarter, 2f);
            Blit(quarter, half, 2f);
            return half;
        }
        catch (Exception error)
        {
            Disable(error);
            return source;
        }

        void Blit(Texture2D from, RenderTarget2D to, float scale)
        {
            batch.GraphicsDevice.SetRenderTarget(to);
            Rectangle region = scale < 1 ? new Rectangle(0, 0, to.Width * 2, to.Height * 2) : from.Bounds;
            batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp);
            try
            {
                batch.Draw(from, Vector2.Zero, region, Color.White, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
            }
            finally
            {
                batch.End();
            }
        }
    }

    private void Disable(Exception error)
    {
        unavailable = true;
        warn($"Login background blur unavailable ({error.GetType().Name}). Keeping the original world view.");
    }

    public void Dispose()
    {
        world?.Dispose();
        half?.Dispose();
        quarter?.Dispose();
        eighth?.Dispose();
        world = half = quarter = eighth = null;
    }
}
