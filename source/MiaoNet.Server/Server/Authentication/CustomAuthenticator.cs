using MiaoNet.Shared;

namespace MiaoNet.Server;

public sealed class CustomAuthenticator : IMiaoAuthenticator
{
    public async Task<AuthenticationResult> AuthenticateAsync(byte[] authenticationData, bool isAuthorize, CancellationToken cancellationToken)
    {
        PlayerInfo info = RefBinarySerialization.Deserialize<PlayerInfo>(authenticationData);
        // Only the forum can authorize gradients.
        if (info.Gradient is not null)
            info = new(info.AuthID, info.Name, info.Prefix, info.AvatarUrl, Color.White);

        return AuthenticationResult.Success(info);
    }
}
