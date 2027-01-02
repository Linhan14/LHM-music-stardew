using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace FloatingLyrics;

/// <summary>A private index of files selected by the player. Audio and lyrics stay in place.</summary>
internal sealed class LocalMusicCatalog : IPlayableMusicCatalog
{
    internal const string AudioFilter = "*.mp3;*.flac;*.wav;*.m4a;*.aac;*.wma";
    private static readonly HashSet<string> AudioTypes = new(AudioFilter.Split(';').Select(s => s[1..]), StringComparer.OrdinalIgnoreCase);
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private readonly string indexPath;
    private readonly object writeLock = new();
    private readonly ConcurrentDictionary<string, (DateTime Stamp, MusicSong Song)> tracks = new(Paths);
    private long nextId;
    private volatile Playlist[]? lists;
    private bool indexUnreadable;

    // A folder or M3U replaces its previous snapshot on reimport. Loose files in
    // the same folder are appended without pulling in unselected songs.
    private sealed record Playlist(string Name, string Source, bool Loose, string[] Files);

    public LocalMusicCatalog(string indexPath) => this.indexPath = indexPath;

    public MusicProvider Provider => MusicProvider.Local;
    public bool HasPlaylists => Lists.Length > 0;

    private Playlist[] Lists
    {
        get
        {
            if (lists is { } ready)
                return ready;
            lock (writeLock)
            {
                if (lists is not null)
                    return lists;
                if (!File.Exists(indexPath))
                    return lists = Array.Empty<Playlist>();
                try
                {
                    using var file = File.OpenRead(indexPath);
                    var loaded = JsonSerializer.Deserialize<Playlist[]>(file);
                    // Removable drives may be disconnected at startup. Validate
                    // syntax here, and check actual drive availability off-thread.
                    if (loaded is not null && loaded.All(p => p is { Name.Length: > 0, Source.Length: > 0, Files.Length: > 0 } &&
                        p.Files.All(f => !string.IsNullOrEmpty(f) && IsDrivePath(f) && AudioTypes.Contains(Path.GetExtension(f)))))
                        return lists = loaded;
                }
                catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or ArgumentException) { }
                // Do not overwrite an unreadable library with an empty index.
                indexUnreadable = true;
                return lists = Array.Empty<Playlist>();
            }
        }
    }

    public Task ImportAsync(string[] selection, bool folder, CancellationToken token) => Task.Run(() =>
    {
        try
        {
            var incoming = new List<Playlist>();
            var loose = new List<string>();
            foreach (string item in selection)
            {
                token.ThrowIfCancellationRequested();
                if (!IsLocalPath(item))
                    continue;
                string path = Path.GetFullPath(item);
                if (folder)
                {
                    var files = Directory.EnumerateFiles(path).Where(file =>
                    {
                        token.ThrowIfCancellationRequested();
                        return AudioTypes.Contains(Path.GetExtension(file));
                    }).OrderBy(file => file, Paths);
                    AddList(new DirectoryInfo(path).Name, path, false, files);
                }
                else if (IsPlaylist(path))
                    AddList(Path.GetFileNameWithoutExtension(path), path, false, ReadPlaylist(path, token));
                else if (AudioTypes.Contains(Path.GetExtension(path)))
                    loose.Add(path);
            }
            foreach (var group in loose.GroupBy(path => Path.GetDirectoryName(path)!, Paths))
                AddList(new DirectoryInfo(group.Key).Name, group.Key, true, group);

            if (incoming.Count == 0)
                throw new MusicServiceException("local.empty");
            lock (writeLock)
            {
                var updated = Lists.ToList();
                if (indexUnreadable)
                    throw new MusicServiceException("local.save-error");
                foreach (Playlist list in incoming)
                {
                    int index = updated.FindIndex(p => Paths.Equals(p.Source, list.Source));
                    if (index < 0)
                        updated.Add(list);
                    else
                        updated[index] = list.Loose ? updated[index] with { Files = updated[index].Files.Union(list.Files, Paths).ToArray() } : list;
                }
                Save(updated.ToArray(), token);
            }

            void AddList(string name, string source, bool singleFiles, IEnumerable<string> paths)
            {
                string[] files = paths.Distinct(Paths).Where(file =>
                {
                    token.ThrowIfCancellationRequested();
                    return File.Exists(file);
                }).ToArray();
                if (files.Length > 0)
                    incoming.Add(new Playlist(name, source, singleFiles, files));
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new MusicServiceException("local.read-error");
        }
    }, token);

    private void Save(Playlist[] updated, CancellationToken token)
    {
        string temporary = indexPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
            using (var file = File.Create(temporary))
                JsonSerializer.Serialize(file, updated);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, indexPath, overwrite: true);
            lists = updated;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new MusicServiceException("local.save-error");
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool IsPlaylist(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".m3u" or ".m3u8";

    // Only local drive paths. Never interpret URLs, device paths or network shares as audio.
    private static bool IsDrivePath(string path) => path.Length >= 3 && path[0] is >= 'a' and <= 'z' or >= 'A' and <= 'Z' &&
        path[1] == ':' && path[2] is '\\' or '/' && !path.AsSpan(2).Contains(':');

    private static bool IsLocalPath(string path) => IsDrivePath(path) &&
        new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram;

    private static IEnumerable<string> ReadPlaylist(string path, CancellationToken token)
    {
        string directory = Path.GetDirectoryName(path)!;
        foreach (string raw in ReadText(path, 8 * 1024 * 1024, token).Split('\n'))
        {
            token.ThrowIfCancellationRequested();
            string line = raw.Trim().Trim('"');
            if (line.Length == 0 || line[0] == '#')
                continue;
            if (line.StartsWith("file:", StringComparison.OrdinalIgnoreCase) &&
                Uri.TryCreate(line, UriKind.Absolute, out var uri) && uri.IsFile && !uri.IsUnc)
                line = uri.LocalPath;
            if (!AudioTypes.Contains(Path.GetExtension(line)) || (line.Contains(':') && !Path.IsPathFullyQualified(line)))
                continue;
            string full;
            try { full = Path.GetFullPath(line, directory); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (IsLocalPath(full))
                yield return full;
        }
    }

    private static string ReadText(string path, int limit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var file = File.OpenRead(path);
        if (file.Length > limit)
            throw new InvalidDataException();
        using var reader = new StreamReader(file, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        try { return reader.ReadToEnd(); }
        catch (DecoderFallbackException)
        {
            // Older Chinese players often write ANSI (GBK) M3U and LRC files.
            file.Position = 0;
            using var legacy = new StreamReader(file, CodePagesEncodingProvider.Instance.GetEncoding(936) ?? Encoding.UTF8);
            return legacy.ReadToEnd();
        }
    }

    public Task<MusicPlaylist[]> GetAccountPlaylistsAsync(CancellationToken token) =>
        Task.FromResult(Lists.Select((list, i) => new MusicPlaylist(i + 1, list.Name, list.Files.Length)).ToArray());

    public Task<MusicSong[]> GetPlaylistSongsAsync(MusicPlaylist playlist, CancellationToken token) => Task.Run(() =>
        Lists[(int)playlist.Id - 1].Files.Select(path => Describe(path, token)).ToArray(), token);

    public Task<MusicSong[]> SearchAsync(string query, CancellationToken token) => Task.Run(() =>
        Lists.SelectMany(list => list.Files).Distinct(Paths).Select(path => Describe(path, token))
            .Where(song => song.Label.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray(), token);

    private MusicSong Describe(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var file = new FileInfo(path);
        bool available = IsLocalPath(path) && file.Exists;
        DateTime stamp = available ? file.LastWriteTimeUtc : default;
        if (tracks.TryGetValue(path, out var cached) && cached.Stamp == stamp && cached.Song.CanPlay == available)
            return cached.Song;
        string[] parts = Path.GetFileNameWithoutExtension(path).Split(" - ", 2, StringSplitOptions.TrimEntries);
        var tags = available ? LocalMusicFiles.ReadTags(path) : default;
        var song = new MusicSong(cached.Song?.Id ?? Interlocked.Increment(ref nextId), tags.Title ?? parts[^1],
            tags.Artist ?? (parts.Length == 2 ? parts[0] : ""), available, DurationMs: tags.Duration, LocalPath: path);
        tracks[path] = (stamp, song);
        return song;
    }

    public Task<LrcTimeline> GetLyricsAsync(MusicSong song, CancellationToken token) => Task.Run(() =>
    {
        string lyrics = Path.ChangeExtension(song.LocalPath!, ".lrc");
        return File.Exists(lyrics) ? LrcTimeline.Parse(ReadText(lyrics, 1024 * 1024, token)) : LrcTimeline.Empty;
    }, token);

    public Task<Stream> OpenAudioAsync(MusicSong song, MusicAudioDownload download, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (song.LocalPath is not { } path || !IsLocalPath(path) || !AudioTypes.Contains(Path.GetExtension(path)))
            throw new MusicServiceException("local.audio-error");
        return Task.FromResult<Stream>(File.OpenRead(path));
    }
}
