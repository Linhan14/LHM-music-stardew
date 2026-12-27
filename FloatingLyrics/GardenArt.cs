using System.Buffers;
using System.IO.Compression;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace FloatingLyrics;

/// <summary>Premultiplied sprites shared across the signed-in pages of one menu.</summary>
internal sealed class GardenArt : IDisposable
{
    public const int Width = 1120;
    public const int Height = 630;
    public static readonly Rectangle VistaRegion = new(234, 36, 849, 464);
    public Texture2D Board { get; }
    public Texture2D Keys { get; }
    public Texture2D Flowers { get; }
    public Texture2D Vista { get; }
    public Texture2D Record { get; }
    public Texture2D Reflection { get; }
    public Texture2D Foreground { get; }

    public GardenArt(GraphicsDevice device)
    {
        using var archive = new ZipArchive(typeof(GardenArt).Assembly.GetManifestResourceStream("FloatingLyrics.PlayerGarden.zip")
            ?? throw new InvalidDataException("Missing player artwork."), ZipArchiveMode.Read);
        byte[] pixels = ArrayPool<byte>.Shared.Rent(Width * Height * 4);
        try
        {
            Board = Load("board", Width, Height);
            Keys = Load("keys", 224, 280);
            Flowers = Load("garden", 1184, 352);
            Vista = Load("vista", VistaRegion.Width, VistaRegion.Height);
            Record = Load("record", 232, 232);
            Reflection = Load("reflection", 232, 232);
            Foreground = Load("foreground", 272, 180);
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
        }

        Texture2D Load(string id, int width, int height)
        {
            int count = width * height * 4;
            MapleArt.ReadPixels(archive, id, pixels, count);
            var texture = new Texture2D(device, width, height);
            try
            {
                texture.SetData(pixels, 0, count);
                return texture;
            }
            catch
            {
                texture.Dispose();
                throw;
            }
        }
    }

    public void Dispose()
    {
        Board?.Dispose();
        Keys?.Dispose();
        Flowers?.Dispose();
        Vista?.Dispose();
        Record?.Dispose();
        Reflection?.Dispose();
        Foreground?.Dispose();
    }
}
