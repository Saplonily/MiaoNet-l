using System.Diagnostics;
using MiaoNet.Shared;

namespace MiaoNet.Server;

[DebuggerDisplay("{Info} at {Location}")]
public sealed class ServerPlayer
{
    private const int ModBytesPerMillisecond = 128;
    private readonly TokenBucket fireworksTokenBucket;
    private readonly TokenBucket modTraffic = new(interval: 8, capacity: 250);

    internal int[] ProtocolIDs { get; set; } = [];

    internal IPlayerEndpoint Endpoint { get; }

    public ServerChannel Channel { get; internal set; }

    public int ID { get; }

    public PlayerInfo Info { get; }

    public LanguageCode LanguageCode { get; }

    public override string ToString() => $"{Info}(id: {ID})";

    public PlayerLocation Location { get; internal set; }

    public PlayerState? State { get; internal set; }

    private int lastPing = -1;

    /// <summary>
    /// -1 if not measured
    /// Currently written by the heartbeat task, read by the admin panel
    /// </summary>
    public int LastPing
    {
        get => Volatile.Read(ref lastPing);
        internal set => Volatile.Write(ref lastPing, value);
    }

    public PlayerGraphicsInfo? GraphicsInfo { get; internal set; }

    public PlayerGlobalFlags GlobalFlags { get; internal set; }

    internal ServerPlayer(ServerChannel channel, int id, PlayerInfo info, LanguageCode languageCode, IPlayerEndpoint endpoint)
    {
        fireworksTokenBucket = new(
            PlayerLimits.FireworksTokenIntervalMilliseconds,
            PlayerLimits.FireworksBurstCapacity
        );
        Channel = channel;
        ID = id;
        Info = info;
        LanguageCode = languageCode;
        Endpoint = endpoint;
        Location = PlayerLocation.Empty;
    }

    // no concurrent needed
    public bool TryConsumeFireworksToken()
        => fireworksTokenBucket.TryConsume();

    internal bool TryConsumeModTraffic(int payloadSize)
        => modTraffic.TryConsume((payloadSize + ModBytesPerMillisecond - 1) / ModBytesPerMillisecond);
}
