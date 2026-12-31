using MiaoNet.Shared;

namespace MiaoNet.Server;

internal sealed class ServerActivity
{
    private readonly AdminChatBuffer chatBuffer;

    public event Action? OnlinePlayersChanged;
    public event Action<ServerPlayer?, string>? PublicMessage;

    public ServerActivity(AdminChatBuffer chatBuffer)
    {
        this.chatBuffer = chatBuffer;
    }

    public void NotifyOnlinePlayersChanged() => OnlinePlayersChanged?.Invoke();

    public void RecordChat(ServerPlayer player, ChatChannelScope scope, string content)
    {
        string type = scope switch
        {
            ChatChannelScope.Global => "global",
            ChatChannelScope.PlayerChannel => "channel",
            ChatChannelScope.PlayerMap => "map",
            _ => throw new ArgumentOutOfRangeException(nameof(scope))
        };
        bool global = scope == ChatChannelScope.Global;
        chatBuffer.Record(type, global ? null : player.Channel.Info.Name, player.Info.Name, player.Info.AuthID, content);
        if (global)
            PublicMessage?.Invoke(player, content);
    }

    public void RecordAnnouncement(string content)
    {
        chatBuffer.Record("server", null, "服务器", 0, content);
        PublicMessage?.Invoke(null, content);
    }
}
