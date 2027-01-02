using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace FloatingLyrics;

public sealed partial class ModEntry
{
    private TogetherSession? together;
    private readonly Dictionary<long, (Guid Probe, long SentAt, bool Supported)> togetherSupport = new();

    private MusicProvider SignedInProvider()
    {
        MusicProvider provider = config!.Provider;
        return TogetherMessage.Supports(provider) && services![provider].Account is { Profile: not null, HasSession: true }
            ? provider : MusicProvider.None;
    }

    private bool Compatible(IMultiplayerPeer? peer) =>
        peer is { IsSplitScreen: false, HasSmapi: true } && peer.PlayerID != Game1.player.UniqueMultiplayerID &&
        peer.GetMod(ModManifest.UniqueID) is { } mod && !mod.Version.IsOlderThan("1.5.0");

    private IEnumerable<TogetherPeer> TogetherPeers()
    {
        if (!Context.IsWorldReady || !Context.IsMultiplayer)
            yield break;
        foreach (IMultiplayerPeer peer in Helper.Multiplayer.GetConnectedPlayers())
        {
            if (Compatible(peer) && Game1.GetPlayer(peer.PlayerID, onlyOnline: true) is { } farmer && SupportsTogether(peer.PlayerID))
                yield return new TogetherPeer(peer.PlayerID, farmer.Name);
        }
    }

    // Some development builds have the same manifest version but predate
    // Together.v1. Probe only while choosing a friend, and cache positive replies until disconnect.
    private bool SupportsTogether(long playerId)
    {
        long now = Environment.TickCount64;
        if (togetherSupport.TryGetValue(playerId, out var info) && (info.Supported || now - info.SentAt < 15_000))
            return info.Supported;
        Guid probe = Guid.NewGuid();
        togetherSupport[playerId] = (probe, now, false);
        SendTogether(playerId, new() { Kind = TogetherKind.Probe, Session = probe });
        return false;
    }

    private bool SendTogether(long playerId, TogetherMessage message)
    {
        if (!Context.IsWorldReady || !Compatible(Helper.Multiplayer.GetConnectedPlayer(playerId)))
            return false;
        try
        {
            Helper.Multiplayer.SendMessage(message, TogetherMessage.Channel, new[] { ModManifest.UniqueID }, new[] { playerId });
            return true;
        }
        catch (Exception error)
        {
            LogWarning($"Could not send a Listen Together message ({error.GetType().Name}).");
            return false;
        }
    }

    private void OnTogetherMessage(object? sender, ModMessageReceivedEventArgs e)
    {
        if (!Context.IsWorldReady || Context.ScreenId != 0 || e.FromModID != ModManifest.UniqueID ||
            e.Type != TogetherMessage.Channel || !Compatible(Helper.Multiplayer.GetConnectedPlayer(e.FromPlayerID)))
            return;

        TogetherMessage? message;
        try { message = e.ReadAs<TogetherMessage>(); }
        catch (Exception) { return; }
        if (message is null || message.Session == Guid.Empty)
            return;
        if (message.Kind == TogetherKind.Probe)
        {
            SendTogether(e.FromPlayerID, new() { Kind = TogetherKind.Supported, Session = message.Session });
            return;
        }
        if (message.Kind == TogetherKind.Supported)
        {
            if (togetherSupport.TryGetValue(e.FromPlayerID, out var info) && info.Probe == message.Session)
                togetherSupport[e.FromPlayerID] = (info.Probe, info.SentAt, true);
            return;
        }
        if (message.Kind == TogetherKind.Invite && Game1.GetPlayer(e.FromPlayerID, onlyOnline: true) is { } farmer)
            together!.Receive(new TogetherPeer(e.FromPlayerID, farmer.Name), message);
        else if (together!.Peer is { } peer && peer.Id == e.FromPlayerID)
            together.Receive(peer, message);
    }

    private void OnTogetherDisconnect(object? sender, PeerDisconnectedEventArgs e)
    {
        if (Context.ScreenId == 0)
        {
            togetherSupport.Remove(e.Peer.PlayerID);
            together?.PeerLeft(e.Peer.PlayerID);
        }
    }

    private void NotifyTogether(string message, TogetherPeer peer, MusicProvider provider)
    {
        if (!Context.IsWorldReady)
            return;
        Game1.showGlobalMessage(Helper.Translation.Get(message, new
        {
            player = peer.Name,
            platform = Helper.Translation.Get(PlayerMenu.ProviderLabel(provider)).ToString(),
            key = config!.OpenMenuKey.ToString()
        }));
    }
}
