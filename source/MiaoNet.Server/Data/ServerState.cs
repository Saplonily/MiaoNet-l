using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using MiaoNet.Shared;

namespace MiaoNet.Server;

[DebuggerDisplay("Players count = {players.Count}, Channels count = {channels.Count}")]
public sealed class ServerState : IPlayerScope, IDisposable
{
    internal ReaderWriterLockSlim StateLock { get; } = new();

    internal int TickRate { get; set; }

    private const int MaxModProtocols = 16384;
    private readonly Dictionary<ModProtocolInfo, int> modProtocols = new();
    private int nextPlayerID;
    private int nextChannelID;
    // virtual players (e.g. Minecraft bridge players) get negative IDs,
    // so they never collide with real connection IDs
    private int nextVirtualPlayerID;

    private ImmutableDictionary<int, VirtualPlayer> virtualPlayers;
    private ImmutableDictionary<int, ServerPlayer> players;
    private ImmutableDictionary<int, ServerChannel> channels;

    public ImmutableDictionary<int, ServerPlayer> Players => players;

    internal ImmutableDictionary<int, VirtualPlayer> VirtualPlayers => virtualPlayers;

    IEnumerable<ServerPlayer> IPlayerScope.Players => players.Values;

    public ImmutableDictionary<int, ServerChannel> Channels => channels;

    public ServerState(int tickRate = PacketTickRate.Default)
    {
        if (!PacketTickRate.IsValid(tickRate))
            throw new ArgumentOutOfRangeException(nameof(tickRate), tickRate, "Frame rate must be between 1 and 60 Hz.");

        TickRate = tickRate;
        nextPlayerID = nextChannelID = 0;

        virtualPlayers = ImmutableDictionary<int, VirtualPlayer>.Empty;
        players = ImmutableDictionary<int, ServerPlayer>.Empty;
        channels = ImmutableDictionary<int, ServerChannel>.Empty
            .Add(
                ChannelInfo.MainChannelID,
                new ServerChannel(ChannelInfo.MainChannelID, new ChannelInfo("main"))
            );
    }

    internal ServerChannel MainChannel => channels[ChannelInfo.MainChannelID];

    internal int AllocatePlayerID() 
        => Interlocked.Increment(ref nextPlayerID);

    public void Dispose() 
        => StateLock.Dispose();

    internal int[] RegisterModProtocols(IReadOnlyList<ModProtocolInfo> protocols)
    {
        Debug.Assert(StateLock.IsWriteLockHeld);
        if (protocols.Count == 0)
            return [];

        int remaining = MaxModProtocols - modProtocols.Count;
        if (protocols.Count > remaining && protocols.Count(p => !modProtocols.ContainsKey(p)) > remaining)
            throw new InvalidDataException("The server's NetMod protocol table is full.");

        int[] ids = new int[protocols.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ModProtocolInfo protocol = protocols[i];
            if (!modProtocols.TryGetValue(protocol, out int id))
            {
                id = modProtocols.Count + 1;
                modProtocols.Add(protocol, id);
            }
            ids[i] = id;
        }
        return ids;
    }

    public ServerChannel CreateNewChannel(ChannelInfo channelInfo)
    {
        int id = Interlocked.Increment(ref nextChannelID);
        ServerChannel channel = new(id, channelInfo);
        return channel;
    }

    internal VirtualPlayer CreateNewVirtualPlayer(PlayerInfo playerInfo, ServerChannel channel)
    {
        int id = Interlocked.Decrement(ref nextVirtualPlayerID);
        return new(channel, id, playerInfo);
    }

    internal void AddVirtualPlayer(VirtualPlayer player)
    {
        Debug.Assert(player.ID < 0);
        bool result = ImmutableInterlocked.Update(ref virtualPlayers, (d, p) => d.Add(p.ID, p), player);
        Debug.Assert(result);
    }

    internal bool RemoveVirtualPlayer(int id, [NotNullWhen(true)] out VirtualPlayer? player)
    {
        if (!virtualPlayers.TryGetValue(id, out player))
            return false;
        bool result = ImmutableInterlocked.Update(ref virtualPlayers, (d, p) => d.Remove(p.ID), player);
        Debug.Assert(result);
        return true;
    }

    public bool TryGetChannelByName(string name, [NotNullWhen(true)] out ServerChannel? channel)
    {
        foreach (var c in channels.Values)
        {
            if (c.Info.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                channel = c;
                return true;
            }
        }
        channel = null;
        return false;
    }

    public void AddPlayer(ServerPlayer player)
    {
        ServerMap? map = player.Channel.GetMap(player.Location.Map);
        using (new ServerMapWriteLockScope(map))
            AddPlayerCore(player);
    }

    private void AddPlayerCore(ServerPlayer player)
    {
        bool result = ImmutableInterlocked.Update(ref players, (d, c) => d.Add(c.ID, c), player);
        Debug.Assert(result);
        player.Channel.OnAddPlayer(player);
    }

    public void AddChannel(ServerChannel channel)
    {
        bool result = ImmutableInterlocked.Update(ref channels, (d, c) => d.Add(c.ID, c), channel);
        Debug.Assert(result);
    }

    public void RemovePlayer(ServerPlayer player)
    {
        ServerMap? map = player.Channel.GetMap(player.Location.Map);
        using (new ServerMapWriteLockScope(map))
            RemovePlayerCore(player);
    }

    private void RemovePlayerCore(ServerPlayer player)
    {
        bool result = ImmutableInterlocked.Update(ref players, (d, c) => d.Remove(c.ID), player);
        Debug.Assert(result);
        player.Channel.OnRemovePlayer(player);
        TryRemoveEmptyChannel(player.Channel);
    }

    public void PlayerChannelMove(ServerPlayer player, ServerChannel from, ServerChannel to)
    {
        ServerMap? fromMap = from.GetMap(player.Location.Map);
        ServerMap? toMap = to.GetMap(player.Location.Map);
        using (new ServerMapWriteLockScope(fromMap, toMap))
            PlayerChannelMoveCore(player, from, to);
    }

    internal void PlayerChannelMoveCore(ServerPlayer player, ServerChannel from, ServerChannel to)
    {
        Debug.Assert(channels.ContainsValue(from));
        Debug.Assert(channels.ContainsValue(to));

        from.OnRemovePlayer(player);
        player.Channel = to;
        to.OnAddPlayer(player);
        TryRemoveEmptyChannel(from);
    }

    /// <summary>
    /// Removes the channel if it is empty and not an always-retained channel
    /// (main channel, or channels marked persistent like the Minecraft bridge channel).
    /// Does nothing otherwise.
    /// </summary>
    private void TryRemoveEmptyChannel(ServerChannel channel)
    {
        if (channel.Players.Count == 0 && channel.ID != ChannelInfo.MainChannelID && !channel.IsPersistent)
        {
            bool result = ImmutableInterlocked.Update(ref channels, (d, c) => d.Remove(c.ID), channel);
            Debug.Assert(result);
        }
    }
}
