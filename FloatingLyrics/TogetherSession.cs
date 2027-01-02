namespace FloatingLyrics;

/// <summary>One invitation or one two-player session per game. All transitions run on the game thread.</summary>
internal sealed class TogetherSession
{
    private const int InviteMs = 60_000;
    private const int HeartbeatMs = 2000;
    private const int TimeoutMs = 15_000;
    private readonly MusicPlayback playback;
    private readonly Func<MusicProvider> signedIn;
    private readonly Func<long, TogetherMessage, bool> send;
    private readonly Action<string, TogetherPeer, MusicProvider> notify;
    private readonly Func<long> now;
    private Guid id;
    private long lastSeen;
    private long lastStateAt;
    private long lastBatchAt;
    private int sequence;
    private int track;
    private int seek;
    private int queue;
    private int count;
    private int sent;
    private int delay;
    private int skipped;
    private int skippedQueue;
    private int unavailableTrack;
    private bool playing;
    private (int Revision, int Count, MusicSong? First) sentOrder;

    public TogetherRole Role { get; private set; }
    public TogetherPeer? Peer { get; private set; }
    public MusicProvider Provider { get; private set; }
    public Func<IEnumerable<TogetherPeer>> Peers { get; }
    public bool CanAccept => Role == TogetherRole.Invited && OnPlatform;
    public bool CanInvite => Role == TogetherRole.Idle && TogetherMessage.Supports(signedIn()) &&
        signedIn() == playback.CatalogProvider && HasSong;
    private bool HasSong => playback.Song is { CanPlay: true, LocalPath: null } &&
        playback.Status is PlaybackStatus.Opening or PlaybackStatus.Playing or PlaybackStatus.Paused;
    private bool OnPlatform => Provider == signedIn() && Provider == playback.CatalogProvider;

    public TogetherSession(MusicPlayback playback, Func<MusicProvider> signedIn, Func<IEnumerable<TogetherPeer>> peers,
        Func<long, TogetherMessage, bool> send, Action<string, TogetherPeer, MusicProvider> notify, Func<long>? now = null)
    {
        this.playback = playback;
        this.signedIn = signedIn;
        Peers = peers;
        this.send = send;
        this.notify = notify;
        this.now = now ?? (() => Environment.TickCount64);
    }

    public void Invite(TogetherPeer peer)
    {
        if (!CanInvite || !Peers().Any(p => p.Id == peer.Id))
            return;
        Begin(TogetherRole.Inviting, peer, Guid.NewGuid(), signedIn());
        Send(new() { Kind = TogetherKind.Invite });
    }

    public void Accept()
    {
        if (!CanAccept)
            return;
        Role = TogetherRole.Listening;
        lastSeen = now();
        playback.BeginListening();
        Send(new() { Kind = TogetherKind.Accept });
    }

    public void Leave() => Finish(null, Role == TogetherRole.Invited ? TogetherKind.Decline : TogetherKind.Leave);

    public void PeerLeft(long playerId)
    {
        if (Peer?.Id == playerId)
            Finish("together.disconnected");
    }

    private void Begin(TogetherRole role, TogetherPeer peer, Guid session, MusicProvider provider)
    {
        Role = role;
        Peer = peer;
        id = session;
        Provider = provider;
        lastSeen = now();
        sequence = track = seek = queue = count = sent = skipped = delay = unavailableTrack = 0;
        lastStateAt = lastBatchAt = 0;
        playing = false;
        sentOrder = default;
    }

    private void Finish(string? reason, TogetherKind reply = TogetherKind.None)
    {
        if (Peer is not { } peer)
            return;
        if (reply != TogetherKind.None)
            send(peer.Id, new() { Kind = reply, Session = id, Provider = Provider });
        if (Role == TogetherRole.Listening)
            playback.EndListening();
        playback.IsLeading = false;
        sentOrder = default;
        Peer = null;
        Role = TogetherRole.Idle;
        if (reason is not null)
            notify(reason, peer, Provider);
    }

    private void Send(TogetherMessage message)
    {
        message.Session = id;
        message.Provider = Provider;
        if (Peer is { } peer && !send(peer.Id, message))
            Finish("together.disconnected");
    }

    public void Receive(TogetherPeer peer, TogetherMessage message)
    {
        if (message.Session == Guid.Empty || !TogetherMessage.Supports(message.Provider))
            return;
        if (message.Kind == TogetherKind.Invite)
        {
            if (Role == TogetherRole.Idle)
            {
                Begin(TogetherRole.Invited, peer, message.Session, message.Provider);
                notify("together.invitation", peer, Provider);
            }
            else if (peer.Id != Peer?.Id || id != message.Session)
                send(peer.Id, new() { Kind = TogetherKind.Busy, Session = message.Session, Provider = message.Provider });
            return;
        }
        if (peer.Id != Peer?.Id || id != message.Session || Provider != message.Provider)
            return;

        switch (message.Kind)
        {
            case TogetherKind.Decline when Role == TogetherRole.Inviting:
                Finish("together.declined");
                break;
            case TogetherKind.Busy when Role == TogetherRole.Inviting:
                Finish("together.busy");
                break;
            case TogetherKind.Leave:
                Finish("together.ended");
                break;
            case TogetherKind.Failed:
                Finish("together.failed");
                break;
            case TogetherKind.Exhausted when Role == TogetherRole.Listening:
                Finish("together.exhausted");
                break;
            case TogetherKind.Accept when Role == TogetherRole.Inviting:
                if (!OnPlatform || !HasSong)
                {
                    Finish("together.ended", TogetherKind.Leave);
                    return;
                }
                Role = TogetherRole.Leading;
                playback.IsLeading = true;
                lastSeen = now();
                notify("together.joined", peer, Provider);
                Update();
                break;
            case TogetherKind.State when Role == TogetherRole.Listening && playback.IsListening && OnPlatform:
                ReceiveState(message);
                break;
            case TogetherKind.Queue when Role == TogetherRole.Listening && playback.IsListening && OnPlatform:
                ReceiveQueue(message);
                break;
            case TogetherKind.Ack when Role == TogetherRole.Leading && message.Sequence == sequence:
                if (message.Track != playback.TrackRevision || message.Queue != queue || message.Offset < 0 || message.Offset > sent)
                    return;
                lastSeen = now();
                // This measures a round trip on one machine. The two wall clocks can disagree.
                delay = (int)Math.Clamp((lastSeen - lastStateAt) / 2, 0, 1000);
                if (message.Ready && playback.Status is PlaybackStatus.Playing or PlaybackStatus.Paused)
                    skipped = 0;
                if (sent == count && lastBatchAt < lastStateAt)
                    sent = message.Offset; // retry a missing batch on the next heartbeat
                break;
            case TogetherKind.Unavailable when Role == TogetherRole.Leading && playback.IsLeading && OnPlatform:
                if (message.Track == track && track == playback.TrackRevision && unavailableTrack != track)
                {
                    lastSeen = now();
                    SkipUnavailable();
                }
                break;
        }
    }

    public void Update()
    {
        if (Role == TogetherRole.Idle)
            return;
        bool pending = Role is TogetherRole.Inviting or TogetherRole.Invited;
        long time = now();
        if (time - lastSeen >= (pending ? InviteMs : TimeoutMs))
        {
            Finish(pending ? "together.expired" : "together.disconnected", TogetherKind.Leave);
            return;
        }
        // Allow an invitee to open F8 and sign in before accepting.
        if (Role == TogetherRole.Invited)
            return;
        if (!OnPlatform || Role == TogetherRole.Inviting && !HasSong ||
            Role == TogetherRole.Leading && !playback.IsLeading || Role == TogetherRole.Listening && !playback.IsListening)
        {
            Finish("together.ended", TogetherKind.Leave);
            return;
        }
        if (pending)
            return;

        if (playback.Status == PlaybackStatus.Error || playback.IsShortPreview)
        {
            if (!playback.IsShortPreview && playback.NoticeKey is not ("online.unavailable" or "online.preview-only"))
                Finish("together.failed", TogetherKind.Failed);
            else if (Role == TogetherRole.Leading)
                SkipUnavailable();
            else if (unavailableTrack != track)
                ReportUnavailable();
            return;
        }
        if (Role == TogetherRole.Leading)
        {
            if (!HasSong || playback.QueueCount > TogetherMessage.MaxQueue)
                Finish("together.ended", TogetherKind.Leave);
            else
                Publish(time);
        }
    }

    private void SkipUnavailable()
    {
        unavailableTrack = playback.TrackRevision;
        if (skippedQueue != playback.QueueRevision)
        {
            skipped = 0;
            skippedQueue = playback.QueueRevision;
        }
        int limit = playback.Mode == PlaybackMode.Heart ? 6 : playback.QueueCount + (playback.QueueIndex < 0 ? 1 : 0);
        if (++skipped >= limit || !playback.SkipUnavailableTogether())
        {
            playback.Stop();
            Finish("together.exhausted", TogetherKind.Exhausted);
            return;
        }
        if (skipped == 1)
            notify("together.skipped", Peer!, Provider);
    }

    private void Publish(long time)
    {
        var order = (playback.QueueRevision, playback.QueueCount, playback.QueueCount > 0 ? playback.QueuedSong(0) : null);
        bool changed = queue == 0 || order != sentOrder;
        if (changed)
        {
            sentOrder = order;
            queue++;
            sent = 0;
            count = playback.QueueCount;
        }
        bool live = playback.Status == PlaybackStatus.Playing && playback.WantsPlaying;
        if (changed || track != playback.TrackRevision || seek != playback.SeekRevision ||
            playing != live || time - lastStateAt >= HeartbeatMs)
        {
            lastStateAt = time;
            track = playback.TrackRevision;
            seek = playback.SeekRevision;
            playing = live;
            Send(new()
            {
                Kind = TogetherKind.State, Sequence = ++sequence, Track = track, Queue = queue,
                State = new()
                {
                    Song = TogetherSong.From(playback.Song!), Count = count, Index = playback.QueueIndex,
                    Mode = playback.Mode, Playing = live, Position = playback.PositionMs, Seek = seek, Delay = delay
                }
            });
        }

        // The first state starts playback immediately, even for a very large playlist.
        // Send the rest incrementally, never on every progress update.
        if (Role != TogetherRole.Leading || sent >= count || time - lastBatchAt < 30)
            return;
        lastBatchAt = time;
        var batch = new TogetherSong[Math.Min(TogetherMessage.BatchSize, count - sent)];
        for (int i = 0; i < batch.Length; i++)
            batch[i] = TogetherSong.From(playback.QueuedSong(sent + i));
        Send(new() { Kind = TogetherKind.Queue, Queue = queue, Offset = sent, Songs = batch });
        sent += batch.Length;
    }

    private void ReceiveState(TogetherMessage message)
    {
        if (message.Sequence <= sequence || message.Track < Math.Max(1, track) || message.Queue < Math.Max(1, queue) ||
            message.State is not { IsValid: true } state || state.Song?.Read(Provider) is not { } song ||
            message.Queue == queue && state.Count != count)
            return;

        lastSeen = now();
        bool first = sequence == 0;
        sequence = message.Sequence;
        playback.FollowLeader(state, song, message.Track != track, message.Queue != queue, state.Seek != seek);
        track = message.Track;
        seek = state.Seek;
        queue = message.Queue;
        count = state.Count;
        if (first)
            notify("together.joined", Peer!, Provider);
        if (unavailableTrack == track)
            ReportUnavailable();
        else
            Send(new()
            {
                Kind = TogetherKind.Ack, Sequence = sequence, Track = track, Queue = queue, Offset = playback.QueueCount,
                Ready = playback.Status is PlaybackStatus.Playing or PlaybackStatus.Paused
            });
    }

    private void ReportUnavailable()
    {
        unavailableTrack = track;
        Send(new() { Kind = TogetherKind.Unavailable, Track = track });
    }

    private void ReceiveQueue(TogetherMessage message)
    {
        if (message.Queue != queue || message.Offset != playback.QueueCount ||
            message.Songs is not { Length: > 0 and <= TogetherMessage.BatchSize } batch ||
            batch.Length + message.Offset > count)
            return;
        var songs = new MusicSong[batch.Length];
        for (int i = 0; i < batch.Length; i++)
        {
            if (batch[i]?.Read(Provider) is not { } song)
                return;
            songs[i] = song;
        }
        playback.AppendSharedTracks(songs);
    }
}
