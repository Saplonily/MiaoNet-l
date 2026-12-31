using System.Diagnostics.CodeAnalysis;
using MiaoNet.Shared;

namespace MiaoNet.Server;

public readonly struct AuthenticationResult
{
    public AuthenticationResultType Type { get; }

    public SuspensionInfo? Suspension { get; }

    public string? SuspendMessage => Suspension is null ? null
        : Suspension.Message ?? $"你已被封禁，解封时间：{Suspension.Until.ToLocalTime():yyyy-MM-dd HH:mm}";

    public PlayerInfo? PlayerInfo { get; }

    public byte[]? TokenData { get; }

    internal bool HasUniqueAuthID { get; }

    [MemberNotNullWhen(false, nameof(PlayerInfo))]
    public readonly bool IsFailed => PlayerInfo is null;

    private AuthenticationResult(
        AuthenticationResultType type,
        PlayerInfo? playerInfo = null,
        bool hasUniqueAuthID = false,
        byte[]? tokenData = null,
        SuspensionInfo? suspension = null
    )
    {
        Type = type;
        PlayerInfo = playerInfo;
        HasUniqueAuthID = hasUniqueAuthID;
        TokenData = tokenData;
        Suspension = suspension;
    }

    public static AuthenticationResult Success(PlayerInfo playerInfo, bool hasUniqueAuthID = false)
        => new(AuthenticationResultType.Success, playerInfo, hasUniqueAuthID);

    public static AuthenticationResult Suspended(SuspensionInfo suspension)
        => new(AuthenticationResultType.Suspended, suspension: suspension);

    public static AuthenticationResult InvalidTokenData => new(AuthenticationResultType.InvalidTokenData);

    public static AuthenticationResult LoginExpired => new(AuthenticationResultType.LoginExpired);

    public static AuthenticationResult InternalServerError => new(AuthenticationResultType.InternalServerError);

    public static AuthenticationResult InvalidPlayerName => new(AuthenticationResultType.InvalidPlayerName);

    public static AuthenticationResult AlreadyLoggedIn => new(AuthenticationResultType.AlreadyLoggedIn);

    internal AuthenticationResult WithTokenData(byte[] tokenData)
        => new(Type, PlayerInfo, HasUniqueAuthID, tokenData, Suspension);
}
