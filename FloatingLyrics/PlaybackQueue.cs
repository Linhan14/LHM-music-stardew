namespace FloatingLyrics;

internal enum PlaybackMode { ListLoop, Shuffle, RepeatOne, Heart }

internal sealed class PlaybackQueue
{
    private MusicSong[] tracks = Array.Empty<MusicSong>();
    private int[] shuffled = Array.Empty<int>();

    public PlaybackMode Mode { get; private set; } = PlaybackMode.ListLoop;
    public int Count => tracks.Length;
    public int Index { get; private set; } = -1;
    public MusicSong this[int index] => tracks[Mode == PlaybackMode.Shuffle ? shuffled[index] : index];

    public void Load(MusicSong[] songs, int startIndex)
    {
        tracks = songs;
        if (Mode == PlaybackMode.Shuffle)
            Shuffle(startIndex);
        else
            Index = Math.Max(0, startIndex);
    }

    public void CycleMode(bool includeHeart = false)
    {
        int trackIndex = Index >= 0 && Mode == PlaybackMode.Shuffle ? shuffled[Index] : Index;
        Mode = Mode switch
        {
            PlaybackMode.ListLoop => PlaybackMode.Shuffle,
            PlaybackMode.Shuffle => PlaybackMode.RepeatOne,
            PlaybackMode.RepeatOne when includeHeart => PlaybackMode.Heart,
            _ => PlaybackMode.ListLoop
        };

        if (Mode == PlaybackMode.Shuffle)
            Shuffle(trackIndex);
        else
            Index = trackIndex;
    }

    public void ResumeAt(MusicSong? current)
    {
        // For a recommendation outside the source list, leave the cursor on
        // the original song so that the following song will play next.
        if (current is null)
            return;
        int index = Array.FindIndex(tracks, item => item.Id == current.Id && item.Mid == current.Mid);
        if (index >= 0)
            Index = index;
    }

    public MusicSong Select(int index)
    {
        Index = index;
        return this[index];
    }

    public MusicSong Step(int direction) => Select((Index + Count + direction) % Count);

    public void Clear()
    {
        tracks = Array.Empty<MusicSong>();
        shuffled = Array.Empty<int>();
        Index = -1;
    }

    private void Shuffle(int startIndex)
    {
        shuffled = Enumerable.Range(0, tracks.Length).ToArray();
        for (int i = shuffled.Length - 1; i > 0; i--)
        {
            int other = Random.Shared.Next(i + 1);
            (shuffled[i], shuffled[other]) = (shuffled[other], shuffled[i]);
        }

        if (startIndex >= 0)
        {
            int slot = Array.IndexOf(shuffled, startIndex);
            (shuffled[0], shuffled[slot]) = (shuffled[slot], shuffled[0]);
        }
        Index = Count > 0 ? 0 : -1;
    }
}
