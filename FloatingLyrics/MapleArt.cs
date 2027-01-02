using System.IO.Compression;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace FloatingLyrics;

/// <summary>Loads baked 3D poses on demand and reuses the sprite textures.</summary>
internal sealed class MapleArt : IDisposable
{
    public const int BoardLastFrame = 40;
    public const int TreeLastFrame = 60;
    public const int ScanLastFrame = 64;
    private const int TurnSteps = 10; // 0.45 degrees between adjacent views on each side.
    private const int Substeps = 32;
    private readonly ZipArchive archive = new(typeof(MapleArt).Assembly.GetManifestResourceStream("FloatingLyrics.ProviderMaple.zip")
        ?? throw new InvalidDataException("Missing maple artwork."), ZipArchiveMode.Read);
    private ZipArchive? scanArchive;
    private readonly byte[] pixels = new byte[1000 * 450 * 4];
    private readonly Dictionary<string, (Texture2D Image, int Frame, int Turn)> textures = new();
    private readonly (int Index, byte[]? Data)[] poses = new (int, byte[]?)[2];

    public Texture2D Tree(GraphicsDevice device, int frame, float turn)
    {
        int pose = frame == TreeLastFrame
            ? (int)MathF.Round(Math.Clamp(turn, -1, 1) * TurnSteps * Substeps)
            : 0;
        return Read(device, "tree", frame, 1000, 450, pose);
    }
    public Texture2D Board(GraphicsDevice device, string track, int frame) => Read(device, track, frame, 336, 300);
    public Texture2D Leaf(GraphicsDevice device, int index) => Read(device, $"leaf/{index}", -1, 40, 40);
    public Texture2D Scan(GraphicsDevice device, int frame) => Read(device, "scan", frame, 1000, 450);
    public Texture2D Controls(GraphicsDevice device) => Read(device, "controls", -1, 1000, 450);

    private Texture2D Read(GraphicsDevice device, string track, int frame, int width, int height, int turn = 0)
    {
        textures.TryGetValue(track, out var cached);
        Texture2D? image = cached.Image;
        if (image is not null && !image.IsDisposed && image.GraphicsDevice == device &&
            cached.Frame == frame && cached.Turn == turn)
            return image;

        int length = width * height * 4;
        byte[] source = pixels;
        if (track == "tree" && frame == TreeLastFrame)
            source = TurnedTree(turn);
        else if (track == "plank")
        {
            // Reuse the original board's joinery. Tile the clear section over
            // the relief once, before alpha blending the custom signs.
            ReadPixels($"netease/{BoardLastFrame}", pixels, length);
            for (int y = 32; y < 87; y++)
                Buffer.BlockCopy(pixels, (y * width + 134) * 4, pixels, (y * width + 43) * 4, 52 * 4);
        }
        else
            ReadPixels(frame < 0 ? track : $"{track}/{frame}", pixels, length);

        if (image is null || image.IsDisposed || image.GraphicsDevice != device)
        {
            image?.Dispose();
            image = new Texture2D(device, width, height);
            textures[track] = (image, int.MinValue, 0);
        }
        image.SetData(source, 0, length);
        textures[track] = (image, frame, turn);
        return image;
    }

    private void ReadPixels(string name, byte[] target, int length)
    {
        ZipArchive source = archive;
        if (name == "controls" || name.StartsWith("scan/", StringComparison.Ordinal))
            source = scanArchive ??= new ZipArchive(typeof(MapleArt).Assembly.GetManifestResourceStream("FloatingLyrics.MapleScan.zip")
                ?? throw new InvalidDataException("Missing scanner artwork."), ZipArchiveMode.Read);
        ReadPixels(source, name, target, length);
    }

    internal static void ReadPixels(ZipArchive source, string name, byte[] target, int length)
    {
        ZipArchiveEntry? entry = source.GetEntry(name);
        if (entry?.Length != length)
            throw new InvalidDataException($"Invalid artwork {name}.");
        using Stream stream = entry.Open();
        int offset = 0;
        while (offset < length)
        {
            int read = stream.Read(target, offset, length - offset);
            if (read == 0)
                throw new EndOfStreamException(name);
            offset += read;
        }
    }

    private byte[] TurnedTree(int turn)
    {
        int index = turn / Substeps;
        byte[] near = Pose(index);
        int fraction = Math.Abs(turn % Substeps);
        if (fraction == 0)
            return near;

        // Blend premultiplied colours before compositing so thin twigs don't leave
        // a second silhouette. Process red/blue and green/alpha in pairs.
        var a = MemoryMarshal.Cast<byte, uint>(near.AsSpan());
        var b = MemoryMarshal.Cast<byte, uint>(Pose(index + Math.Sign(turn)).AsSpan());
        var result = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
        const uint mask = 0x00ff00ff, round = 0x00800080;
        uint wb = (uint)fraction * (256 / Substeps), wa = 256 - wb;
        for (int i = 0; i < result.Length; i++)
        {
            uint x = a[i], y = b[i];
            uint rb = (x & mask) * wa + (y & mask) * wb + round;
            uint ga = ((x >> 8) & mask) * wa + ((y >> 8) & mask) * wb + round;
            result[i] = ((rb >> 8) & mask) | (ga & ~mask);
        }
        return pixels;
    }

    private byte[] Pose(int index)
    {
        // Neighbouring poses always use different slots, even through zero.
        ref var slot = ref poses[index & 1];
        if (slot.Data is null || slot.Index != index)
        {
            byte[] data = slot.Data ?? new byte[pixels.Length];
            ReadPixels(index == 0 ? $"tree/{TreeLastFrame}" : $"turn/{index}", data, data.Length);
            slot = (index, data);
        }
        return slot.Data;
    }

    public void Dispose()
    {
        foreach (var item in textures.Values)
            item.Image.Dispose();
        textures.Clear();
        scanArchive?.Dispose();
        archive.Dispose();
    }
}
