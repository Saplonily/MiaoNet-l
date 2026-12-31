using System.Text;
using MiaoNet.ClientShared;
using MiaoNet.Shared;

namespace Celeste.Mod.MiaoNet;

partial class MiaoNetContext
{
    private abstract class ConnectionState
    {
        protected ConnectionState(MiaoNetSessionLifetime lifetime) => Lifetime = lifetime;

        public MiaoNetSessionLifetime Lifetime { get; }
    }

    private sealed class ConnectingState : ConnectionState
    {
        public ConnectingState(MiaoNetSessionLifetime lifetime, AvatarConfig avatarConfig, ModProtocolSnapshot protocols) : base(lifetime)
        {
            AvatarConfig = avatarConfig;
            Protocols = protocols;
        }

        public ModProtocolSnapshot Protocols { get; }

        public AvatarConfig AvatarConfig { get; }
        public ConnectionEstablishStage? DisplayedStage { get; set; }
    }

    private sealed class ConnectedState : ConnectionState
    {
        public ConnectedState(
            MiaoNetSessionLifetime lifetime,
            MiaoNetSession session,
            ClientState clientState,
            ModProtocolSnapshot protocols
        )
            : base(lifetime)
        {
            Session = session;
            ClientState = clientState;
            Protocols = protocols;
        }

        public MiaoNetSession Session { get; }
        public ClientState ClientState { get; }
        public ModProtocolSnapshot Protocols { get; }
    }

    private sealed class DisconnectingState : ConnectionState
    {
        public DisconnectingState(MiaoNetSessionLifetime lifetime) : base(lifetime) { }

        public bool PendingConnect { get; set; }
    }

    private void RequestConnect()
    {
        if (connectionState is ConnectingState or ConnectedState)
            return;
        if (connectionState is DisconnectingState disconnecting)
        {
            // The previous connection has not been fully released yet; remember the intent
            // so it can start right after the state becomes idle again.
            disconnecting.PendingConnect = true;
            return;
        }

        var settings = MiaoNetModule.Settings;
        var language = GameLanguage.GetLanguageCode(Dialog.Language.Id);
        ModProtocolSnapshot protocols = network.CreateSnapshot();
#if USE_CELEMIAO_AUTH
        authenticationCode = ClientRC.AuthenticationCode;
        byte[]? tokenData = settings.TokenData;
        if (authenticationCode is null && (tokenData is null || tokenData.Length == 0))
        {
            StatusComponent.ShowStatusMessage(Dialog.Get("miaonet_connection_status_no_token"));
            return;
        }
        byte[] authenticationData = authenticationCode is not null
            ? Encoding.UTF8.GetBytes(authenticationCode)
            : tokenData!.ToArray();
        HandshakeData handshakeData = new("Celeste Mod dev", language, authenticationCode is not null, authenticationData, protocols.Protocols);
#else
        string? name = settings.Name;
        if (string.IsNullOrEmpty(name))
        {
            StatusComponent.ShowStatusMessage(Dialog.Get("miaonet_connection_status_no_name"));
            return;
        }
        if (!NameValidator.IsValid(name))
        {
            StatusComponent.ShowStatusMessage(ConnectionStatus.InvalidPlayerName);
            return;
        }
        string avatarUrl = settings.UseExternalAvatar
            ? settings.AvatarUrl ?? ""
            : $"mn_atlases://{settings.AvatarPortrait}";
        PlayerInfo playerInfo = new(-1, name, settings.Prefix ?? "", avatarUrl, Color.White);
        HandshakeData handshakeData = new("Celeste Mod dev", language, false, RefBinarySerialization.Serialize(playerInfo), protocols.Protocols);
#endif
        ClientConnectionOptions options = new(
            TargetServer,
            TargetPort,
            handshakeData,
            CheckRevocation: !settings.IgnoreCertRevocationStatus,
            ClientConnectionOptions.DefaultConnectTimeout,
            ClientConnectionOptions.DefaultIdleTimeout
        );
        connectionState = new ConnectingState(
            MiaoNetSessionLifetime.Start(options),
            settings.GetAvatarConfig(),
            protocols
        );
        StatusComponent.ShowStatusMessage(ConnectionStatus.Connecting, true);
    }

    internal void OnProtocolsChanged()
    {
        CancelPendingConnect();
        if (connectionState is ConnectingState or ConnectedState)
        {
            StatusComponent.ShowStatusMessage(Dialog.Get("miaonet_connection_status_mods_changed"));
            BeginDisconnect();
        }
    }

    private void BeginDisconnect()
    {
        if (connectionState is null or DisconnectingState)
            return;

        connectionState.Lifetime.RequestClose();
        EndGameConnection(connectionState.Lifetime);
    }

    private void CancelPendingConnect()
    {
        if (connectionState is DisconnectingState disconnecting)
            disconnecting.PendingConnect = false;
    }

    private void EndGameConnection(MiaoNetSessionLifetime lifetime)
    {
        // Callbacks may request a reconnect. Defer it until both game cleanup and network release finish.
        connectionState = new DisconnectingState(lifetime);
        CleanupGameConnection();
        TryCompleteDisconnect();
    }

    private void CleanupGameConnection()
    {
        List<CleanupStep> cleanupSteps =
        [
            new("disconnect mod protocols", network.Disconnect),
            new("complete disconnected requests", requestAdapter.Disconnect),
            new("clear name textures", GradientNameRenderer.Clear),
            new("clear frame queues", frameBuffer.Clear),
        ];
        cleanupSteps.AddRange(componentHost.DisconnectSteps());
        cleanupSteps.Add(new("unregister avatar emojis", AvatarLoader.Unload));

        List<CleanupFailure> failures = [.. BestEffortCleanup.Run(cleanupSteps, [])];

        foreach (CleanupFailure failure in failures)
        {
            Logger.Error(LT.MiaoNet, $"Failed to {failure.StepName}.");
            Logger.LogDetailed(failure.Exception, LT.MiaoNet);
        }

        hasComponentFocus = false;
    }

    private void TryCompleteDisconnect()
    {
        if (connectionState is not DisconnectingState disconnecting)
            return;

        bool released = disconnecting.Lifetime.Completion.IsCompleted;
#if USE_CELEMIAO_AUTH
        ApplyHandshakeAck(disconnecting.Lifetime);
#endif
        if (!released)
            return;

#if USE_CELEMIAO_AUTH
        authenticationCode = null;
#endif
        connectionState = null;

        if (disconnecting.PendingConnect)
            Connect();
    }

    private void ObserveConnectionState()
    {
        switch (connectionState)
        {
        case ConnectingState connecting:
            // Sample completion first so a racing ACK cannot be skipped when leaving this state.
            bool established = connecting.Lifetime.Established.IsCompleted;
#if USE_CELEMIAO_AUTH
            ApplyHandshakeAck(connecting.Lifetime);
#endif
            if (established)
                CompleteEstablish(connecting);
            else
                UpdateEstablishProgress(connecting);
            break;
        case ConnectedState connected when connected.Lifetime.Completion.IsCompleted:
            CompleteSession(connected);
            break;
        case DisconnectingState:
            TryCompleteDisconnect();
            break;
        }
    }

#if USE_CELEMIAO_AUTH
    private void ClearUsedAuthenticationCode()
    {
        // ClientRC may already have received a new code for a pending reconnect.
        if (authenticationCode is not null && ClientRC.AuthenticationCode == authenticationCode)
            ClientRC.AuthenticationCode = null;
        authenticationCode = null;
    }

    private void ApplyHandshakeAck(MiaoNetSessionLifetime lifetime)
    {
        HandshakeAckData? ack = lifetime.TakeHandshakeAck();
        if (ack is null)
            return;

        ClearUsedAuthenticationCode();
        if (ack.AuthenticationData is not { Length: > 0 } nextToken)
            return;

        MiaoNetModule.Settings.TokenData = nextToken;
        try
        {
            MiaoNetModule.Instance.SaveSettings();
        }
        catch (Exception e)
        {
            Logger.Warn(LT.MiaoNetConnection, $"登录凭据写入设置失败 ({e.GetType().Name})。");
        }
    }
#endif

    private void UpdateEstablishProgress(ConnectingState connecting)
    {
        ConnectionEstablishStage? stage = connecting.Lifetime.Stage;
        if (stage is null || connecting.DisplayedStage == stage)
            return;

        connecting.DisplayedStage = stage;
        StatusComponent.ShowStatusMessage(ConnectionStatus.DescribeEstablishProgress(stage.Value), true);
    }

    private void CompleteEstablish(ConnectingState connecting)
    {
        MiaoNetSession session;
        try
        {
            session = connecting.Lifetime.Established.GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            Logger.Error(LT.MiaoNetConnection, "Connection establishment failed.");
            Logger.LogDetailed(e, LT.MiaoNetConnection);
#if USE_CELEMIAO_AUTH
            if (e is ConnectionException { AuthenticationResult: AuthenticationResultType.InvalidTokenData })
                ClearUsedAuthenticationCode();
#endif
            StatusComponent.ShowStatusMessage(ConnectionStatus.DescribeEstablishFailure(e));
            EndGameConnection(connecting.Lifetime);
            return;
        }

        PacketClientInitial packetClientInitial = session.Initial;
        Logger.Info(LT.MiaoNetConnection, $"Server set client frame tick rate to {packetClientInitial.TickRate} Hz.");
#if USE_CELEMIAO_AUTH
        MiaoNetModule.Settings.LastName = packetClientInitial.SelfPlayerInfo.Name;
#endif
        ConnectedState connected = new(
            connecting.Lifetime,
            session,
            new ClientState(packetClientInitial, connecting.AvatarConfig),
            connecting.Protocols
        );
        connectionState = connected;
        OnEstablished(connected);
    }

    private void CompleteSession(ConnectedState connected)
    {
        ConnectionEndInfo end = connected.Lifetime.Completion.Result;
        if (end.Kind == ConnectionEndKind.Error && end.Error is not null)
        {
            Logger.Error(LT.MiaoNetConnection, "Connection session failed.");
            Logger.LogDetailed(end.Error, LT.MiaoNetConnection);
        }
        else if (end.Kind == ConnectionEndKind.RemoteDisconnect)
        {
            Logger.Info(
                LT.MiaoNetConnection,
                $"Received a disconnect packet: reason {end.RemoteReason}, message \"{end.Message}\"."
            );
        }

        StatusComponent.ShowStatusMessage(ConnectionStatus.DescribeEnd(end));
        EndGameConnection(connected.Lifetime);
    }
}