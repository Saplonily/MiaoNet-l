using System.Collections.Immutable;
using MiaoNet.Shared;
using Microsoft.Extensions.Logging;

namespace MiaoNet.Server;

internal sealed class ServerAdministration : IServerAdministration
{
    private readonly ServerState serverState;
    private readonly ServerPacketBroadcaster broadcaster;
    private readonly ServerActivity activity;
    private readonly TemporaryFreezeStore temporaryFreezeStore;
    private readonly ILogger<ServerAdministration> logger;

    public ServerAdministration(
        ServerState serverState,
        ServerPacketBroadcaster broadcaster,
        ServerActivity activity,
        TemporaryFreezeStore temporaryFreezeStore,
        ILogger<ServerAdministration> logger
    )
    {
        this.serverState = serverState;
        this.broadcaster = broadcaster;
        this.activity = activity;
        this.temporaryFreezeStore = temporaryFreezeStore;
        this.logger = logger;
        logger.LogInformation(AppEvents.Server, "Client frame tick rate is {TickRate} Hz.", serverState.TickRate);
    }

    public int OnlinePlayersCount => serverState.Players.Count;

    public int ChannelsCount => serverState.Channels.Count;

    public int TickRate
    {
        get
        {
            using var stateLock = serverState.StateLock.AcquireReadLock();
            return serverState.TickRate;
        }
    }

    public bool KickPlayer(int playerID, string reason, int? freezeMinutes = null)
    {
        if (!serverState.Players.TryGetValue(playerID, out var player))
            return false;
        if (freezeMinutes is int minutes)
            temporaryFreezeStore.Freeze(player.Info.AuthID, TimeSpan.FromMinutes(minutes));
        player.Endpoint.Disconnect(DisconnectReason.Kicked, reason);
        Announce(freezeMinutes is null
            ? $"玩家 {player.Info.Name} 已被踢出服务器，原因：{reason}"
            : $"玩家 {player.Info.Name} 已被管理员踢出并临时冻结 {freezeMinutes} 分钟，原因：{reason}");
        return true;
    }

    public void KickByAuthID(int authID, string reason)
    {
        List<string> names = [];
        foreach (var player in serverState.Players.Values)
        {
            if (player.Info.AuthID != authID)
                continue;
            player.Endpoint.Disconnect(DisconnectReason.Kicked, reason);
            names.Add(player.Info.Name);
        }
        if (names.Count > 0)
            Announce($"玩家 {string.Join('、', names)} 因为 {reason} 被封禁");
    }

    public ServerStatusSnapshot GetStatusSnapshot()
    {
        using var statusLock = serverState.StateLock.AcquireReadLock();
        var virtualPlayers = serverState.VirtualPlayers.Values.ToLookup(p => p.Channel);
        return new(
            serverState.Players.Count,
            serverState.VirtualPlayers.Count,
            serverState.TickRate,
            serverState.Channels.Select(channel => new ServerStatusSnapshot.Channel(
                channel.Key,
                channel.Value.Info.Name,
                channel.Value.IsPrivate,
                channel.Value.Players.Select(static player => new ServerStatusSnapshot.Player(
                    player.ID,
                    player.Info.Name,
                    player.Info.Prefix,
                    player.Location.ToString(),
                    player.LastPing
                ) { AuthID = player.Info.AuthID }).Concat(virtualPlayers[channel.Value].Select(static player =>
                    new ServerStatusSnapshot.Player(player.ID, player.Info.Name, player.Info.Prefix, player.Location.ToString(), null)
                )).ToImmutableArray()
            )).ToImmutableArray()
        );
    }

    public bool TrySetTickRate(int tickRate)
    {
        if (!PacketTickRate.IsValid(tickRate))
            return false;

        // Serialize broadcasts with registration so a joining client cannot miss an update.
        using var stateLock = serverState.StateLock.AcquireWriteLock();
        if (serverState.TickRate != tickRate)
        {
            serverState.TickRate = tickRate;
            broadcaster.Queue(new PacketTickRate(tickRate), serverState.Players.Values);
            logger.LogInformation(AppEvents.Server, "Client frame tick rate changed to {TickRate} Hz.", tickRate);
        }
        return true;
    }

    public void Announce(string message)
    {
        activity.RecordAnnouncement(message);
        PacketChatMessage packet = new(DateTime.UtcNow, ChatMessageType.Server, null, null, message);
        broadcaster.Queue(packet, serverState.Players.Values);
    }
}
