using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using MiaoNet.ClientShared;
using MiaoNet.Shared;
using Microsoft.Xna.Framework.Graphics;

namespace Celeste.Mod.MiaoNet;

public sealed partial class MiaoNetContext
{
    private ConnectionState? connectionState;
#if USE_CELEMIAO_AUTH
    private string? authenticationCode;
#endif
    private readonly ConcurrentQueue<Action> mainThreadQueue;

    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(10);
    private readonly PlayerFrameBuffer frameBuffer = new();
    private readonly AvatarLoader avatarLoader = new();
    private readonly ComponentHost componentHost;
    private readonly MainThreadRequestAdapter requestAdapter;
    private readonly ClientPacketProcessor packetProcessor;
    private readonly ModNetwork network;

    private bool hasComponentFocus;

    internal ModShareManager ModShareManager { get; } = new();

    public event Action<ClientState>? ClientInitialized;

#if DEBUG
    public string TargetServer { get; set; } = "127.0.0.1";
#else
    public string TargetServer { get; set; } = "main.server.celemiao.com";
#endif

    public int TargetPort { get; set; } = 21473;

    public bool HasComponentFocus
    {
        get => hasComponentFocus;
        set { SafeGuard.Assert(hasComponentFocus != value); hasComponentFocus = value; }
    }

    public bool IsSuitableToOpenUI
    {
        get
        {
            var scene = Engine.Scene;
#pragma warning disable IDE0260
            return scene.Entities.Any(e => e is KeyboardConfigUI or ButtonConfigUI or MiaoNetEmoteEditorMenu) == false &&
                   // we can't check TextInputEXT.IsTextInputActive since ImGuiHelper is always activating it
                   ((scene as Overworld)?.Current is not OuiFileNaming and not UI.OuiModOptionString) &&
                   !scene.Entities.OfType<TextMenu>().Any(m => m.Items.Any(i => i is TextMenuExt.Modal { Visible: true })) &&
                   // do not open ui when it's teleporting using CollabLobbyUI
                   // but why level.Overlay is null at this time??
                   scene is not LevelLoader &&
                   !HasComponentFocus &&
                   (scene as Level)?.Overlay == null;
#pragma warning restore IDE0260
        }
    }

    public bool HasConnection => connectionState is ConnectedState;

    public bool NeedsBackdropBlur =>
        HasConnection &&
        MiaoNetModule.Settings.BlurredBackground &&
        (ChatComponent.NeedsBackdropBlur || PlayerListComponent.Active);

    public bool IsConnecting => connectionState is ConnectingState;

    public bool IsConnected => connectionState is ConnectedState;

    public bool IsDisconnecting => connectionState is DisconnectingState;

    public bool IsBusy => connectionState is not null;

    public ClientState? ClientState => (connectionState as ConnectedState)?.ClientState;

    internal ClientPacketProcessor PacketProcessor => packetProcessor;

    internal PlayerFrameBuffer FrameBuffer => frameBuffer;

    public MainComponent MainComponent => componentHost.MainComponent;

    public PlayerListComponent PlayerListComponent => componentHost.PlayerListComponent;

    public EmoteComponent EmoteComponent => componentHost.EmoteComponent;

    public ChatComponent ChatComponent => componentHost.ChatComponent;

    public StatusComponent StatusComponent => componentHost.StatusComponent;

    internal CompanionComponent Companion => componentHost.Companion;

    internal MiaoNetContext(ModNetwork network)
    {
        this.network = network;
        RuntimeHelpers.RunClassConstructor(typeof(MiaoNetFont).TypeHandle);

        mainThreadQueue = new();
        requestAdapter = new();
        ClientRequestPacketHandler requestHandler = new(this);
        packetProcessor = new(frameBuffer, requestHandler);
        packetProcessor.PlayerJoined += LoadAvatarFor;
        componentHost = new(this);
        packetProcessor.PlayerProtocolsReceived += network.PlayerJoined;
        packetProcessor.PlayerLeft += network.PlayerLeft;
        packetProcessor.ModMessageReceived += network.Receive;
        avatarLoader.Loaded += Companion.AvatarLoaded;
    }

    public void QueueOnMainThread(Action action)
        => mainThreadQueue.Enqueue(action);

    public void Connect()
    {
        RequestConnect();
    }

    public void OnConnected()
        => componentHost.OnConnected();

    public void Disconnect()
    {
        CancelPendingConnect();
        DisconnectCore();
    }

    private void DisconnectCore()
    {
        if (connectionState is ConnectingState)
        {
            StatusComponent.ShowStatusMessage(ConnectionStatus.Cancelled);
            BeginDisconnect();
        }
        else if (connectionState is ConnectedState)
        {
            StatusComponent.ShowStatusMessage(ConnectionStatus.Disconnected);
            BeginDisconnect();
        }
    }

    public void DisconnectByException(Exception exception)
    {
        CancelPendingConnect();
        StatusComponent.ShowStatusMessage(ConnectionStatus.DisconnectedWithLocalReason(exception.Message));
        BeginDisconnect();
    }

    public void OnDisconnected()
        => BeginDisconnect();

    public void Update()
    {
        try
        {
            while (mainThreadQueue.TryDequeue(out var item))
                item();

            ObserveConnectionState();

            requestAdapter.Update();

            StatusComponent.Update();
            ChatComponent.UpdateBackdrop();

            if (connectionState is not ConnectedState connected)
                return;

            MiaoNetSession session = connected.Session;

            while (mainThreadQueue.TryDequeue(out var item))
                item();

            // A handler may disconnect or replace the session; packets captured from the
            // old session must not be dispatched into the new state.
            while (ReferenceEquals(connectionState, connected) && session.TryReadPacket(out EnvelopedPacket frame))
                packetProcessor.Dispatch(connected.ClientState, frame);

            if (!ReferenceEquals(connectionState, connected))
                return;

            frameBuffer.Consume(connected.ClientState, Engine.RawDeltaTime, MiaoNetModule.Settings.EnableFrameInterpolation);

            if (!ReferenceEquals(connectionState, connected))
                return;

            componentHost.Update();
        }
        catch (Exception e)
        {
            Logger.Error(LT.MiaoNet, "Exception occurred while updating.");
            Logger.LogDetailed(e, LT.MiaoNet);
            DisconnectByException(e);
        }
    }

    private void OnEstablished(ConnectedState connected)
    {
        PacketClientInitial packetClientInitial = connected.Session.Initial;
        ClientInitialized?.Invoke(connected.ClientState);
        if (!ReferenceEquals(connectionState, connected))
            return;
        StatusComponent.ShowStatusMessage(ConnectionStatus.Connected);
        foreach (var line in packetClientInitial.JoinMessage.EnumerateLines())
            ChatComponent.AddLocalChat(MiaoNetChatText.CreateAnnouncement(line.ToString()));
        if (!ReferenceEquals(connectionState, connected))
            return;
        OnConnected();
        if (!ReferenceEquals(connectionState, connected))
            return;
        if (connected.ClientState.ShowAvatar)
            foreach (var player in connected.ClientState.AllPlayers)
                LoadAvatarFor(player);
        network.Connect(connected.Protocols, packetClientInitial, connected.ClientState, connected.Session.TryQueuePacket);
    }

    private void LoadAvatarFor(OnlinePlayer player)
    {
        if (connectionState is not ConnectedState connected)
            return;

        ClientState state = connected.ClientState;
        AvatarConfig avatarConfig = state.AvatarConfig;
        if (!avatarConfig.ShowAvatar)
            return;

        avatarLoader.Load(
            player,
            avatarConfig,
            action => QueueOnMainThread(() =>
            {
                // A player who left within this session must not get a late registration.
                if (ReferenceEquals(state, ClientState)
                    && state.TryGetPlayerOrSelf(player.ID, out var current) && ReferenceEquals(current, player))
                    action();
            })
        );
    }

    public void Render()
    {
        bool backdropApplied = MiaoNetBlur.EndFrame(this);
        BeginRender();
        try
        {
            if (!backdropApplied)
                ChatComponent.RenderBackdrop();
            if (HasConnection)
                componentHost.RenderConnected();
            componentHost.RenderStatus();
        }
        catch (Exception e)
        {
            Logger.Error(LT.MiaoNet, "Exception occurred while rendering.");
            Logger.LogDetailed(e, LT.MiaoNet);
            DisconnectByException(e);
        }
        finally
        {
            EndRender();
        }
    }

    public static void BeginRender() => BeginRender(RasterizerState.CullNone);

    private static void BeginRender(RasterizerState rasterizer)
    {
        Draw.SpriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.LinearClamp,
            DepthStencilState.None,
            rasterizer,
            null,
            Engine.ScreenMatrix
        );
    }

    internal readonly struct VerticalClip : IDisposable
    {
        private static readonly RasterizerState Scissor = new() { CullMode = CullMode.None, ScissorTestEnable = true };
        private readonly Rectangle previous;

        public VerticalClip(float top, float bottom)
        {
            EndRender();
            var device = Engine.Instance.GraphicsDevice;
            previous = device.ScissorRectangle;
            var viewport = device.Viewport;
            int y = viewport.Y + (int)MathF.Round(top * Engine.ScreenMatrix.M22);
            int end = viewport.Y + (int)MathF.Round(bottom * Engine.ScreenMatrix.M22);
            device.ScissorRectangle = new Rectangle(viewport.X, y, viewport.Width, end - y);
            BeginRender(Scissor);
        }

        public void Dispose()
        {
            EndRender();
            Engine.Instance.GraphicsDevice.ScissorRectangle = previous;
            BeginRender();
        }
    }

    public static void EndRender()
    {
        Draw.SpriteBatch.End();
    }

    public void QueuePacket(IContextualPacket packet)
        => QueuePacket(default, packet);

    internal bool TryQueuePacket(IContextualPacket packet)
        => connectionState is ConnectedState connected && connected.Session.TryQueuePacket(packet);

    public void QueuePacket(PacketEnvelope envelope, IContextualPacket packet)
    {
        SafeGuard.Assert(connectionState is ConnectedState);
        ((ConnectedState)connectionState).Session.TryQueuePacket(envelope, packet);
    }

    /// <summary>
    /// Sends a request over the live session. The completion callback runs once on the game
    /// main thread, from Update or during disconnection. A connection that becomes unavailable
    /// before delivery produces ConnectionEnded, even if its response has already arrived.
    /// </summary>
    public void Request<TResponse>(
        IPacketRequest<TResponse> request,
        Action<RequestResult<TResponse>> onCompleted,
        TimeSpan? timeout = null
    ) where TResponse : IPacketResponse
    {
        SafeGuard.Assert(connectionState is ConnectedState);
        ConnectedState connected = (ConnectedState)connectionState;
        Task<RequestResult<TResponse>> task = connected.Session.RequestAsync(
            request,
            timeout ?? DefaultRequestTimeout,
            CancellationToken.None
        );
        requestAdapter.Track(
            task,
            () => ReferenceEquals(connected, connectionState),
            onCompleted
        );
    }

    public void Response<TResponse>(PacketEnvelope requestEnvelope, TResponse response)
        where TResponse : IPacketResponse
    {
        SafeGuard.Assert(connectionState is ConnectedState);
        ((ConnectedState)connectionState).Session.TryRespond(requestEnvelope, response);
    }
}
