using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FloatingLyrics;

// Read-only KuGou lists, following Spica-Kg's field mapping (see Spica-Kg-LICENSE.txt).
internal sealed class KuGouCatalog : IStreamingMusicCatalog, IHeartCatalog
{
    private readonly KuGouAccount account;
    public MusicProvider Provider => account.Client.Provider;

    public KuGouCatalog(KuGouAccount account) => this.account = account;

    public async Task<HeartBatch> GetHeartAsync(HeartRequest request, CancellationToken token)
    {
        JsonElement data = await account.Client.HeartRadioAsync(account.Current, request, token).ConfigureAwait(false);
        return ReadHeartRadio(data);
    }

    internal static HeartBatch ReadHeartRadio(JsonElement data)
    {
        if (MusicJson.Field(data, "song_list").ValueKind != JsonValueKind.Array)
            throw new MusicServiceException("online.response");
        var songs = new List<MusicSong>();
        foreach (JsonElement item in MusicJson.Array(data, "song_list"))
        {
            if (MapTrack(item, songs.Count + 1) is not { CanPlay: true } track)
                continue;
            long radioId = MusicJson.Number(item, "songid");
            long id = track.Id > 0 ? track.Id : MusicJson.Number(item, "album_audio_id");
            if (id <= 0)
                id = radioId;
            long seconds = MusicJson.Number(item, "time_length");
            if (seconds <= 0)
                seconds = MusicJson.Number(item, "duration");
            string artist = track.Artist.Length > 0 ? track.Artist : FirstText(item, "singername", "singer_name");
            if (artist.Length == 0)
                artist = string.Join("、", MusicJson.Array(item, "authors").Select(a => FirstText(a, "author_name", "name"))
                    .Where(name => name.Length > 0));
            songs.Add(track with
            {
                Id = id > 0 ? id : -Convert.ToInt64(track.Mid[..14], 16),
                RadioSongId = radioId,
                Artist = artist,
                DurationMs = track.DurationMs > 0 ? track.DurationMs : seconds is > 0 and < 86400 ? seconds * 1000 : 0
            });
        }
        JsonElement mark = MusicJson.Field(data, "cur_mark");
        return new HeartBatch(songs.ToArray(), Cursor: mark.ValueKind is JsonValueKind.String or JsonValueKind.Number ? mark.ToString() : "");
    }

    public Task<MusicSong[]> SearchAsync(string query, CancellationToken token) =>
        SearchAsync(account.Client, account.Current.Device, query, token);

    internal static async Task<MusicSong[]> SearchAsync(KuGouClient client, string device, string query, CancellationToken token)
    {
        query = query.Trim();
        if (query.Length == 0)
            return Array.Empty<MusicSong>();

        JsonElement data = await client.SearchAsync(device, query, token).ConfigureAwait(false);
        JsonElement list = MusicJson.Field(data, "lists");
        if (list.ValueKind != JsonValueKind.Array)
            throw new MusicServiceException("online.response");

        var songs = new List<MusicSong>();
        var seen = new HashSet<long>();
        foreach (JsonElement item in list.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            long id = MusicJson.Number(item, "MixSongID");
            string title = FirstText(item, "OriSongName", "SongName");
            if (id <= 0 || title.Length == 0 || !seen.Add(id))
                continue;
            long duration = MusicJson.Number(item, "Duration");
            string hash = TrackHash(item);
            songs.Add(new MusicSong(id, title, FirstText(item, "SingerName"), hash.Length > 0, Mid: hash,
                DurationMs: duration is > 0 and < 86400 ? duration * 1000 : 0, AlbumId: MusicJson.Number(item, "AlbumID")));
        }
        return songs.ToArray();
    }

    public async Task<MusicPlaylist[]> GetAccountPlaylistsAsync(CancellationToken token)
    {
        KuGouSession session = account.Current;
        var lists = new List<MusicPlaylist>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int page = 1; page <= 20; page++)
        {
            JsonElement data = await account.Client.ListsAsync(session, page, token).ConfigureAwait(false);
            JsonElement items = MusicJson.Field(data, "info");
            if (items.ValueKind != JsonValueKind.Array)
                throw new MusicServiceException("kugou.collection-error");

            foreach (JsonElement item in items.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                if (MusicJson.Number(item, "is_def") == 1)
                    continue;
                // A list's account-local numeric ID and its global collection key are different.
                string key = MusicJson.Field(item, "list_create_gid").ToString().Trim();
                if (string.IsNullOrEmpty(key) || key == "0")
                    key = MusicJson.Field(item, "global_collection_id").ToString().Trim();
                if (key.Length is 0 or > 256 || key == "0" || !seen.Add(key))
                    continue;
                string name = FirstText(item, "name");
                if (name.Length == 0)
                    name = MusicJson.Number(item, "is_def") == 2 ? "我喜欢" : key;
                int count = ReadCount(item, "count") ?? ReadCount(item, "filecount") ?? ReadCount(item, "m_count") ?? -1;
                lists.Add(new MusicPlaylist(MusicJson.Number(item, "listid"), name, count, CollectionId: key));
            }
            if (items.GetArrayLength() < KuGouClient.ListsPerPage)
                break;
        }
        return lists.ToArray();
    }

    private static int? ReadCount(JsonElement item, string field) =>
        int.TryParse(MusicJson.Field(item, field).ToString(), NumberStyles.None,
            CultureInfo.InvariantCulture, out int count) ? count : null;

    public async Task<MusicSong[]> GetPlaylistSongsAsync(MusicPlaylist playlist, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(playlist.CollectionId))
            throw new MusicServiceException("kugou.collection-error");
        KuGouSession session = account.Current;
        var tracks = new List<MusicSong>();
        int offset = 0;
        for (int page = 0; page < 200; page++)
        {
            JsonElement data = await account.Client.TracksAsync(session, playlist.CollectionId, offset, token).ConfigureAwait(false);
            JsonElement songs = MusicJson.Field(data, "songs");
            if (songs.ValueKind != JsonValueKind.Array)
                throw new MusicServiceException("kugou.collection-error");
            int count = songs.GetArrayLength();
            if (count == 0)
                break;
            foreach (JsonElement item in songs.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                offset++;
                if (MapTrack(item, offset) is { } track)
                    tracks.Add(track);
            }
            long total = MusicJson.Number(data, "count");
            if (total > 0 ? offset >= total : count < KuGouClient.TracksPerPage)
                break;
        }
        return tracks.ToArray();
    }

    private sealed record PlaybackSource(IReadOnlyList<Uri> Addresses, string Hash, long Size);

    public async Task<Uri> GetStreamAddressAsync(MusicSong song, CancellationToken token) =>
        (await ResolvePlaybackAsync(song, token).ConfigureAwait(false)).Addresses[0];

    public async Task<Stream> OpenAudioAsync(MusicSong song, MusicAudioDownload download, CancellationToken token)
    {
        PlaybackSource source = await ResolvePlaybackAsync(song, token).ConfigureAwait(false);
        for (int index = 0; index < source.Addresses.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
                if (index + 1 < source.Addresses.Count)
                    attempt.CancelAfter(TimeSpan.FromSeconds(15));
                MemoryStream audio = await download.DownloadAsync(source.Addresses[index], Provider, attempt.Token)
                    .ConfigureAwait(false);
                if (MatchesRecording(audio, source))
                    return audio;
                audio.Dispose();
                throw new MusicServiceException("kugou.media-invalid");
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && index + 1 < source.Addresses.Count)
            {
                // Limit a stalled primary CDN without delaying an explicit track change.
            }
            catch (MusicServiceException ex) when (index + 1 < source.Addresses.Count &&
                ex.MessageKey is "online.request-error" or "online.timeout" or "online.media-download" or "kugou.media-invalid")
            {
                // Retry only addresses from this same authorization response.
            }
        }
        throw new MusicServiceException("online.media-download");
    }

    private static bool MatchesRecording(MemoryStream audio, PlaybackSource source)
    {
        if (source.Size > 0 && source.Size != audio.Length)
            return false;
        if (source.Hash.Length == 0)
            return true;
        // KuGou's file hash is the MD5 of the complete recording, before decoding.
        ReadOnlySpan<byte> bytes = audio.GetBuffer().AsSpan(0, (int)audio.Length);
        return Convert.ToHexString(MD5.HashData(bytes)).Equals(source.Hash, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<PlaybackSource> ResolvePlaybackAsync(MusicSong song, CancellationToken token)
    {
        if (!song.CanPlay || !ValidHash(song.Mid))
            throw new MusicServiceException("online.unavailable");

        JsonElement result = await account.Client.PlaybackAsync(account.Current, song, token).ConfigureAwait(false);
        if (IsPreview(result, song.DurationMs))
            throw new MusicServiceException("online.preview-only");
        string extension = MusicJson.Text(result, "extName");
        if (extension.Length > 0 && !extension.Equals("mp3", StringComparison.OrdinalIgnoreCase))
            throw new MusicServiceException("online.unavailable");

        string hash = MusicJson.Text(result, "hash");
        if (!ValidHash(hash))
            hash = string.Empty;
        long size = MusicJson.Number(result, "fileSize");
        var addresses = new List<Uri>();
        foreach (string field in new[] { "url", "play_url", "backupUrl", "backup_url" })
        {
            JsonElement urls = MusicJson.Field(result, field);
            IEnumerable<JsonElement> sources = urls.ValueKind == JsonValueKind.Array ? urls.EnumerateArray() : new[] { urls };
            foreach (JsonElement source in sources)
            {
                if (source.ValueKind != JsonValueKind.String)
                    continue;
                foreach (string value in source.GetString()!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (MusicAudioDownload.TrySecureAddress(value, Provider) is not { } address)
                        continue;
                    // These concept-edition hosts serve HTTP only. Preserve the original link only when
                    // the authenticated HTTPS response supplies both the expected byte count and file hash.
                    if (Provider == MusicProvider.KuGouLite && hash.Length > 0 && size > 0 &&
                        address.IdnHost is ("fs.youthandroid.kugou.com" or "fs.youthandroid2.kugou.com") &&
                        value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                        address.Query.Length == 0 && address.Fragment.Length == 0)
                        address = new Uri(value);
                    if (!addresses.Contains(address))
                        addresses.Add(address);
                }
            }
        }
        if (addresses.Count == 0)
            throw new MusicServiceException("online.unavailable");
        return new PlaybackSource(addresses.OrderByDescending(u => u.Scheme == "https").Take(3).ToArray(), hash, size);
    }

    private static bool IsPreview(JsonElement result, long durationMs)
    {
        foreach (JsonProperty property in result.EnumerateObject())
        {
            if (property.Name is "is_free_part" or "isFreePart" or "IsFreePart" or "is_trial" or "isTrial" or "is_preview" or "isPreview" &&
                property.Value.ToString() is "1" or "True" or "true")
                return true;
        }
        // The tracker can omit the preview flag. Compare seconds to the known duration with a rounding margin.
        long seconds = MusicJson.Number(result, "timeLength");
        if (seconds == 0)
            seconds = MusicJson.Number(result, "timelength");
        return seconds > 0 && durationMs > 0 && seconds < durationMs / 1000 - 5;
    }

    public async Task<LrcTimeline> GetLyricsAsync(MusicSong song, CancellationToken token)
    {
        if (!account.HasSession || !song.CanPlay || !ValidHash(song.Mid))
            return LrcTimeline.Empty;
        return await ReadLyricsAsync(account.Client, song, token).ConfigureAwait(false);
    }

    internal static async Task<LrcTimeline> ReadLyricsAsync(KuGouClient client, MusicSong song, CancellationToken token)
    {
        JsonElement search = await client.LyricCandidatesAsync(song, token).ConfigureAwait(false);
        foreach (JsonElement candidate in MusicJson.Array(search, "candidates").Take(5))
        {
            string hash = MusicJson.Text(candidate, "hash");
            if (hash.Length != 0 && !hash.Equals(song.Mid, StringComparison.OrdinalIgnoreCase))
                continue;
            string id = MusicJson.Field(candidate, "id").ToString();
            string key = MusicJson.Text(candidate, "accesskey");
            if (id.Length is 0 or > 24 || !id.All(c => c is >= '0' and <= '9') || key.Length is 0 or > 512)
                continue;
            JsonElement response = await client.LyricContentAsync(id, key, token).ConfigureAwait(false);
            string content = MusicJson.Text(response, "content");
            if (content.Length is 0 or > 1024 * 1024)
                continue;
            content = content.TrimStart('\uFEFF').TrimStart();
            if (!content.StartsWith("[", StringComparison.Ordinal))
            {
                try { content = Encoding.UTF8.GetString(Convert.FromBase64String(content)); }
                catch (FormatException) { continue; }
            }
            LrcTimeline timeline = LrcTimeline.Parse(content.TrimStart('\uFEFF'));
            if (timeline.Verses.Count > 0)
                return timeline;
        }
        return LrcTimeline.Empty;
    }

    private static MusicSong? MapTrack(JsonElement item, int position)
    {
        string title = FirstText(item, "songname");
        string artist = string.Join("、", MusicJson.Array(item, "singerinfo")
            .Select(singer => FirstText(singer, "name")).Where(name => name.Length != 0));
        if (artist.Length == 0)
            artist = FirstText(item, "author_name");
        if (title.Length == 0 || artist.Length == 0)
        {
            string name = FirstText(item, "name", "filename");
            if (name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                name = name[..^4];
            int separator = name.IndexOf(" - ", StringComparison.Ordinal);
            if (artist.Length == 0 && separator > 0)
                artist = name[..separator].Trim();
            if (title.Length == 0)
                title = separator > 0 ? name[(separator + 3)..].Trim() : name;
        }
        if (title.Length == 0)
            return null;
        long id = MusicJson.Number(item, "mixsongid");
        if (id <= 0)
            id = MusicJson.Number(item, "add_mixsongid");
        long ms = MusicJson.Number(item, "timelen");
        string hash = TrackHash(item);
        return new MusicSong(id > 0 ? id : -position, title, artist, hash.Length > 0, Mid: hash,
            DurationMs: ms is > 0 and < 86400000 ? ms : 0, AlbumId: MusicJson.Number(item, "album_id"));
    }

    // Use the same recording for playback and lyrics, including tracks found only in a playlist.
    private static string TrackHash(JsonElement item)
    {
        string hash = FirstText(item, "FileHash", "hash", "filehash", "Hash");
        if (!ValidHash(hash))
            hash = FirstText(MusicJson.Field(item, "audio_info"), "hash_128", "hash");
        return ValidHash(hash) ? hash.ToLowerInvariant() : string.Empty;
    }

    internal static bool ValidHash(string value) =>
        value.Length == 32 && value.All(Uri.IsHexDigit) && value.Any(c => c != '0');

    private static string FirstText(JsonElement item, params string[] fields)
    {
        foreach (string key in fields)
        {
            string value = WebUtility.HtmlDecode(MusicJson.Text(item, key)).Trim();
            if (value.Length > 0)
                return value;
        }
        return string.Empty;
    }
}
