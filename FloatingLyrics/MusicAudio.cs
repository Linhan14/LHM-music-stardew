using System.Net;
using NAudio.Wave;

namespace FloatingLyrics;

internal sealed class MusicAudioDownload : IDisposable
{
    private const int MaxAudioBytes = 48 * 1024 * 1024;
    private readonly HttpClient http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public static Uri SecureAddress(string value, MusicProvider provider) =>
        TrySecureAddress(value, provider) ?? throw new MusicServiceException("online.response");

    internal static Uri? TrySecureAddress(string value, MusicProvider provider)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? address) ||
            address.Scheme is not ("http" or "https") || !address.IsDefaultPort || address.UserInfo.Length > 0 ||
            !IsStreamHost(address.IdnHost, provider))
            return null;

        return address.Scheme == "https" ? address : new UriBuilder(address) { Scheme = "https", Port = -1 }.Uri;
    }

    public async Task<MemoryStream> DownloadAsync(Uri address, MusicProvider provider, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(50));
        Uri? alternate = GetAlternateAddress(address);
        try
        {
            int redirects = 0;
            while (true)
            {
                using HttpResponseMessage response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                    .ConfigureAwait(false);
                if (response.StatusCode is (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or
                    HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect) && response.Headers.Location is { } next)
                {
                    if (redirects++ >= 3)
                        throw new MusicServiceException("online.response");
                    address = SecureAddress(new Uri(address, next).AbsoluteUri, provider);
                    continue;
                }

                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.Gone)
                {
                    if (alternate is not null && address.IdnHost != alternate.IdnHost)
                    {
                        address = alternate;
                        alternate = null;
                        redirects = 0;
                        continue;
                    }
                    throw new MusicServiceException("online.media-download", (int)response.StatusCode);
                }
                if (!response.IsSuccessStatusCode)
                    throw provider == MusicProvider.NetEase ? NeteaseWeb.Error((int)response.StatusCode) :
                        new MusicServiceException(response.StatusCode switch
                    {
                        HttpStatusCode.TooManyRequests => "online.rate-limit",
                        HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => "online.timeout",
                        _ => "online.media-download"
                    }, (int)response.StatusCode);

                long? length = response.Content.Headers.ContentLength;
                if (length is <= 0 or > MaxAudioBytes)
                    throw new MusicServiceException("online.response");
                using Stream input = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                var audio = new MemoryStream(length is { } size ? (int)size : 0);
                try
                {
                    var buffer = new byte[32 * 1024];
                    int read;
                    while ((read = await input.ReadAsync(buffer.AsMemory(), deadline.Token).ConfigureAwait(false)) > 0)
                    {
                        if (audio.Length + read > MaxAudioBytes)
                            throw new MusicServiceException("online.response");
                        audio.Write(buffer, 0, read);
                    }
                    if (audio.Length == 0)
                        throw new MusicServiceException("online.response");
                    audio.Position = 0;
                    return audio;
                }
                catch
                {
                    audio.Dispose();
                    throw;
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new MusicServiceException("online.timeout");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            throw new MusicServiceException("online.request-error");
        }
    }

    internal static bool IsStreamHost(string host, MusicProvider provider) => provider switch
    {
        MusicProvider.NetEase => host.EndsWith(".music.126.net", StringComparison.OrdinalIgnoreCase),
        MusicProvider.QqMusic => host.EndsWith(".stream.qqmusic.qq.com", StringComparison.OrdinalIgnoreCase),
        MusicProvider.KuGouLite or MusicProvider.KuGouMusic => host.EndsWith(".kugou.com", StringComparison.OrdinalIgnoreCase),
        _ => false
    };

    private static Uri? GetAlternateAddress(Uri address)
    {
        string? host = address.IdnHost switch
        {
            "m704.music.126.net" or "m804.music.126.net" or "m801.music.126.net" => "m701.music.126.net",
            "m701.music.126.net" => "m801.music.126.net",
            "m8.music.126.net" => "m7.music.126.net",
            "m7.music.126.net" => "m8.music.126.net",
            _ => null
        };

        // The alternate NetEase CDN receives the same signed resource path and query.
        return host is null ? null : new UriBuilder(address) { Host = host }.Uri;
    }

    public void Dispose() => http.Dispose();
}

internal sealed class MusicAudioTrack : IDisposable
{
    private readonly Stream audio;
    private readonly StreamMediaFoundationReader reader;
    private readonly VolumeWaveProvider16 volumeProvider;
    private readonly WaveOutEvent output;
    private readonly Action<string> warn;
    private volatile TaskCompletionSource<StoppedEventArgs>? playback;
    private long startPosition;
    private long startDeviceBytes;

    public MusicAudioTrack(Stream audio, Action<string> warn)
    {
        this.audio = audio;
        this.warn = warn;
        reader = new StreamMediaFoundationReader(audio);
        output = new WaveOutEvent { DesiredLatency = 120 };
        try
        {
            // Scale the decoded PCM so the game's own sounds keep their original volume.
            volumeProvider = new VolumeWaveProvider16(reader);
            output.Init(volumeProvider);
            DurationMs = (long)reader.TotalTime.TotalMilliseconds;
            if (DurationMs <= 0)
                throw new MusicServiceException("online.audio");
        }
        catch
        {
            output.Dispose();
            reader.Dispose();
            throw;
        }
        output.PlaybackStopped += OnStopped;
    }

    public long DurationMs { get; }
    public long PositionMs => Math.Clamp(startPosition + (output.GetPosition() - startDeviceBytes) * 1000 /
        reader.WaveFormat.AverageBytesPerSecond, 0, DurationMs);
    public Task<StoppedEventArgs>? Completion => playback?.Task;

    public void SetVolume(int percent) => volumeProvider.Volume = percent / 100f;

    public void Play()
    {
        playback ??= new TaskCompletionSource<StoppedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        output.Play();
    }

    public void Pause() => output.Pause();

    public void RequestStop() => output.Stop();

    public void Reposition(long target)
    {
        // Natural completion keeps the device's byte counter. The next pass starts from its current value.
        reader.CurrentTime = TimeSpan.FromMilliseconds(target);
        startPosition = target;
        startDeviceBytes = output.GetPosition();
        playback = null;
    }

    private void OnStopped(object? sender, StoppedEventArgs e) => playback?.TrySetResult(e);

    public void Dispose()
    {
        try
        {
            RequestStop();
        }
        catch (Exception error)
        {
            warn($"Could not stop music audio ({error.GetType().Name}).");
        }
        if (Completion is { IsCompleted: false } pending)
            _ = CloseWhenStoppedAsync(pending);
        else
            Close();
    }

    private async Task CloseWhenStoppedAsync(Task pending)
    {
        try
        {
            await pending.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            warn("Music audio device did not confirm stop.");
        }
        Close();
    }

    private void Close()
    {
        try
        {
            output.PlaybackStopped -= OnStopped;
            try
            {
                output.Dispose();
            }
            finally
            {
                reader.Dispose();
            }
        }
        catch (Exception error)
        {
            warn($"Could not release music audio ({error.GetType().Name}).");
        }
        finally
        {
            audio.Dispose();
        }
    }
}
