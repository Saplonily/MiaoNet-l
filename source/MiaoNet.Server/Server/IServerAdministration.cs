namespace MiaoNet.Server;

public interface IServerAdministration
{
    int OnlinePlayersCount { get; }

    int ChannelsCount { get; }

    int TickRate { get; }

    bool KickPlayer(int playerID, string reason, int? freezeMinutes = null);

    void KickByAuthID(int authID, string reason);

    ServerStatusSnapshot GetStatusSnapshot();

    bool TrySetTickRate(int tickRate);

    void Announce(string message);
}
