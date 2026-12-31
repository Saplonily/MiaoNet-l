using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using MiaoNet.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MiaoNet.Server;

/// <summary>
/// Bridges Minecraft (Paper) servers into MiaoNet over /ws/minecraft.
/// Minecraft players appear as virtual players (negative IDs) in a persistent
/// channel; chat is relayed in both directions. Neither side generates
/// join/leave chat notifications for the other side - only the player
/// lists are synchronized.
/// </summary>
internal sealed class MinecraftBridgeService : IDisposable
{
    public const int ProtocolVersion = 1;

    private const int MaxChatContentLength = 256;

    private const int MaxMessageBytes = 16 * 1024;

    // a Minecraft-grass green for virtual player names
    private static readonly Color VirtualPlayerColor = new(85, 255, 85);

    private static readonly JsonSerializerOptions deserializeOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ILogger<MinecraftBridgeService> logger;
    private readonly ServerState state;
    private readonly ServerPacketBroadcaster broadcaster;
    private readonly ServerActivity activity;
    private readonly AdminChatBuffer adminChatBuffer;
    private readonly MinecraftBridgeOptions options;
    private readonly ConcurrentDictionary<int, MinecraftBridgeSession> sessions = new();
    private int nextSessionID;

    private readonly ServerChannel? minecraftChannel;

    /// <summary>Only valid when <see cref="Enabled"/>; sessions cannot exist otherwise.</summary>
    private ServerChannel Channel => minecraftChannel!;

    public bool Enabled => options.Enabled;

    /// <summary>Null when the bridge is disabled (no channel is created then).</summary>
    public ServerChannel? MinecraftChannel => minecraftChannel;

    public MinecraftBridgeService(
        ILogger<MinecraftBridgeService> logger,
        IOptions<MinecraftBridgeOptions> options,
        ServerState state,
        ServerPacketBroadcaster broadcaster,
        ServerActivity activity,
        AdminChatBuffer adminChatBuffer
    )
    {
        this.logger = logger;
        this.state = state;
        this.broadcaster = broadcaster;
        this.activity = activity;
        this.adminChatBuffer = adminChatBuffer;
        this.options = options.Value;

        if (this.options.Enabled)
        {
            minecraftChannel = GetOrCreateChannel(this.options.ChannelName);
            activity.PublicMessage += OnPublicMessage;
            activity.OnlinePlayersChanged += OnPlayerListChanged;
        }
    }

    public void Dispose()
    {
        activity.PublicMessage -= OnPublicMessage;
        activity.OnlinePlayersChanged -= OnPlayerListChanged;
    }

    private ServerChannel GetOrCreateChannel(string name)
    {
        using var stateLock = state.StateLock.AcquireWriteLock();
        if (state.TryGetChannelByName(name, out var existing))
        {
            existing.IsPersistent = true;
            existing.AllowClientJoin = false;
            return existing;
        }
        ServerChannel channel = state.CreateNewChannel(new ChannelInfo(name));
        channel.IsPersistent = true;
        // virtual players only: real Celeste clients may not join this channel
        channel.AllowClientJoin = false;
        state.AddChannel(channel);
        if (channel.IsPrivate)
        {
            logger.LogWarning(
                AppEvents.Server,
                "Minecraft bridge channel name {name} starts with '!' and is therefore private; "
                + "virtual players in it will be hidden from other channels.",
                name
            );
        }
        logger.LogInformation(AppEvents.Server, "Created persistent Minecraft bridge channel {name} (id {id}).", name, channel.ID);
        return channel;
    }

    #region session lifecycle

    public async Task HandleSessionAsync(WebSocket socket, EndPoint? remote, CancellationToken cancellationToken)
    {
        int id = Interlocked.Increment(ref nextSessionID);
        MinecraftBridgeSession session = new(id, socket, remote?.ToString() ?? "?");
        sessions[id] = session;
        logger.LogInformation(AppEvents.Http, "Minecraft bridge session {id} from {ep} connected.", id, session.Remote);
        try
        {
            await session.SendAsync(
                new
                {
                    type = "hello_ack",
                    serverVersion = Connection.Version.ToString(3),
                    protocol = ProtocolVersion,
                    channelName = Channel.Info.Name
                },
                cancellationToken
            );
            await session.SendAsync(BuildOnlineMessage(), cancellationToken);
            await ReceiveLoopAsync(session, cancellationToken);
        }
        catch (WebSocketException e)
        {
            logger.LogInformation(AppEvents.Http, "Minecraft bridge session {id} socket error: {msg}", id, e.Message);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            sessions.TryRemove(id, out _);
            RemoveAllSessionPlayers(session);
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                }
                catch
                {
                }
            }
            socket.Dispose();
            logger.LogInformation(AppEvents.Http, "Minecraft bridge session {id} disconnected.", id);
        }
    }

    private async Task ReceiveLoopAsync(MinecraftBridgeSession session, CancellationToken cancellationToken)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(MaxMessageBytes);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                using MemoryStream ms = new();
                ValueWebSocketReceiveResult result;
                do
                {
                    result = await session.SocketReceiveAsync(buffer, cancellationToken);
                    if (result.MessageType == WebSocketMessageType.Close)
                        return;
                    ms.Write(buffer, 0, result.Count);
                    if (ms.Length > MaxMessageBytes)
                    {
                        await session.SendAsync(new { type = "error", message = "Message too large." }, cancellationToken);
                        return;
                    }
                } while (!result.EndOfMessage);

                if (result.MessageType != WebSocketMessageType.Text)
                    continue;

                string json = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                await HandleMessageAsync(session, json, cancellationToken);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task HandleMessageAsync(MinecraftBridgeSession session, string json, CancellationToken cancellationToken)
    {
        string? type;
        JsonDocument? doc = null;
        try
        {
            doc = JsonDocument.Parse(json);
            type = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : null;
        }
        catch (JsonException)
        {
            type = null;
        }

        try
        {
            switch (type)
            {
            case "hello":
            {
                var hello = doc!.RootElement.Deserialize<BridgeHelloMessage>(deserializeOptions);
                session.ServerName = hello?.ServerName;
                logger.LogInformation(
                    AppEvents.Http,
                    "Minecraft bridge session {id} says hello from server {name} (protocol {p}).",
                    session.ID, session.ServerName, hello?.Protocol
                );
                break;
            }
            case "players":
            {
                var msg = doc!.RootElement.Deserialize<BridgePlayersMessage>(deserializeOptions);
                if (msg is not null)
                    ApplyPlayersSnapshot(session, msg.Players);
                break;
            }
            case "chat":
            {
                var msg = doc!.RootElement.Deserialize<BridgeChatInMessage>(deserializeOptions);
                if (msg is not null)
                    ApplyChat(session, msg.Player, msg.Content);
                break;
            }
            default:
                await session.SendAsync(new { type = "error", message = "Unknown or missing message type." }, cancellationToken);
                break;
            }
        }
        catch (JsonException e)
        {
            logger.LogWarning(AppEvents.Http, "Malformed bridge message from session {id}: {msg}", session.ID, e.Message);
            await session.SendAsync(new { type = "error", message = "Malformed message." }, cancellationToken);
        }
        finally
        {
            doc?.Dispose();
        }
    }

    #endregion

    #region Minecraft -> MiaoNet

    // the wire PlayerLocation has no coordinate field, so the room string carries
    // "dimension (x, y, z)"; clients render it in the online list as-is
    private static string EncodeRoom(string dimension, double x, double y, double z)
        => dimension.Length == 0
            ? string.Empty
            : $"{dimension} ({(int)Math.Round(x)}, {(int)Math.Round(y)}, {(int)Math.Round(z)})";

    private static PlayerLocation RoomToLocation(string room)
        => room.Length == 0
            ? PlayerLocation.Empty
            : new PlayerLocation("Minecraft", AreaMode.Normal, room);

    private VirtualPlayer AddPlayer(MinecraftBridgeSession session, string name, string room)
    {
        // Clients discard empty channels, including when a snapshot replaces every player.
        if (!Channel.IsPrivate && state.VirtualPlayers.Count == 0)
            broadcaster.Queue(new PacketChannelCreated(Channel.ID, Channel.Info), state.Players.Values);

        PlayerInfo info = new(0, name, "Minecraft", string.Empty, VirtualPlayerColor);
        var player = state.CreateNewVirtualPlayer(info, Channel);
        session.Players.Add(name, player);
        state.AddVirtualPlayer(player);
        int channelID = Channel.IsPrivate ? ChannelInfo.PrivateChannelVirtualID : Channel.ID;
        broadcaster.Queue(new PacketPlayerJoined(channelID, player.ID, info, []), state.Players.Values);
        if (room.Length > 0)
            MovePlayer(player, room);
        return player;
    }

    private void MovePlayer(VirtualPlayer player, string room)
    {
        player.Location = RoomToLocation(room);
        if (!Channel.IsPrivate)
            broadcaster.Queue(new PacketPlayerLocationChangedNotification(player.Location, null),
                state.Players.Values, PacketEnvelope.FromSender(player.ID));
    }

    private void RemovePlayer(VirtualPlayer player)
    {
        state.RemoveVirtualPlayer(player.ID, out _);
        broadcaster.Queue(new PacketPlayerLeft(player.ID), state.Players.Values);
    }

    private void ApplyPlayersSnapshot(MinecraftBridgeSession session, List<BridgePlayerEntry> players)
    {
        Dictionary<string, string> incoming = new(StringComparer.Ordinal);
        foreach (var p in players)
        {
            if (!string.IsNullOrWhiteSpace(p.Name))
                incoming[p.Name.Trim()] = EncodeRoom(p.Dimension?.Trim() ?? string.Empty, p.X, p.Y, p.Z);
        }

        MinecraftPlayerListDiffer.Diff(
            session.Players.ToDictionary(p => p.Key, p => p.Value.Location.Room, StringComparer.Ordinal),
            incoming,
            out var addedNames, out var removedNames, out var movedNames
        );

        // Serialize snapshot changes and notifications with real player registration.
        using var stateLock = state.StateLock.AcquireWriteLock();
        foreach (var name in removedNames)
        {
            RemovePlayer(session.Players[name]);
            session.Players.Remove(name);
        }
        foreach (var name in addedNames)
            AddPlayer(session, name, incoming[name]);
        foreach (var name in movedNames)
            MovePlayer(session.Players[name], incoming[name]);
    }

    private void ApplyChat(MinecraftBridgeSession session, string playerName, string content)
    {
        content = content.Trim();
        if (content.Length == 0)
            return;
        if (content.Length > MaxChatContentLength)
            content = content[..MaxChatContentLength];

        VirtualPlayer player;
        bool global = options.RelayScope is MinecraftRelayScope.Global;
        using (state.StateLock.AcquireWriteLock())
        {
            if (!session.Players.TryGetValue(playerName, out player!))
                player = AddPlayer(session, playerName, string.Empty);

            int chatChannelID = global ? ServerChatChannel.PublicID : ServerChatChannel.ChannelID;
            broadcaster.Queue(
                new PacketChatMessage(DateTime.UtcNow, ChatMessageType.Channel, chatChannelID, player.ID, content),
                global ? state.Players.Values : Channel.Players
            );
        }
        adminChatBuffer.Record(global ? "global" : "channel", global ? null : Channel.Info.Name,
            player.Info.Name, player.Info.AuthID, content);
        RelayChat(player.Info, content, "minecraft", session.ID);
    }

    private void RemoveAllSessionPlayers(MinecraftBridgeSession session)
    {
        using var stateLock = state.StateLock.AcquireWriteLock();
        foreach (var player in session.Players.Values)
            RemovePlayer(player);
        session.Players.Clear();
    }

    #endregion

    #region MiaoNet -> Minecraft

    private static string ColorToHex(Color color)
        => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private object BuildOnlineMessage()
    {
        // real players only: Minecraft servers don't need their own virtual players echoed back
        using var stateLock = state.StateLock.AcquireReadLock();
        var players = state.Players.Values
            .Select(c => new
            {
                id = c.ID,
                name = c.Info.Name,
                prefix = c.Info.Prefix,
                color = ColorToHex(c.Info.Color),
                location = c.Location.ToString(),
                channel = c.Channel.Info.Name
            })
            .ToArray();
        return new { type = "online", players };
    }

    private void OnPlayerListChanged()
    {
        if (sessions.IsEmpty)
            return;
        var msg = BuildOnlineMessage();
        foreach (var (_, session) in sessions)
            session.TrySend(msg);
    }

    private void OnPublicMessage(ServerPlayer? source, string content)
        => RelayChat(source?.Info, content, source is null ? "server" : "global");

    private void RelayChat(PlayerInfo? source, string content, string scope, int? exceptSessionID = null)
    {
        if (sessions.IsEmpty)
            return;

        var msg = new
        {
            type = "chat",
            player = source?.Name ?? "Server",
            prefix = source?.Prefix ?? string.Empty,
            // the MiaoNet client renders "[prefix] name" entirely in this color;
            // null for server announcements (rendered as announcements there)
            color = source is null ? null : ColorToHex(source.Color),
            content,
            scope,
            time = DateTime.UtcNow
        };
        foreach (var (id, session) in sessions)
        {
            if (id != exceptSessionID)
                session.TrySend(msg);
        }
    }

    #endregion
}
