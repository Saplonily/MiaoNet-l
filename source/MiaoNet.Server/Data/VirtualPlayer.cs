using MiaoNet.Shared;

namespace MiaoNet.Server;

internal sealed class VirtualPlayer
{
    public ServerChannel Channel { get; }
    public int ID { get; }
    public PlayerInfo Info { get; }
    public PlayerLocation Location { get; set; } = PlayerLocation.Empty;

    public VirtualPlayer(ServerChannel channel, int id, PlayerInfo info)
    {
        Channel = channel;
        ID = id;
        Info = info;
    }
}
