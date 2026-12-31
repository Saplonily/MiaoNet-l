using MiaoNet.Shared;

namespace Celeste.Mod.MiaoNet;

/// <summary>
/// Loads remote player avatars off the main thread and registers them on it. The caller
/// supplies a posting delegate bound to the connection state the load belongs to, so a
/// result that arrives after the state was replaced is dropped instead of registering
/// an avatar for a session that is no longer active.
/// </summary>
internal sealed class AvatarLoader
{
    public event Action<OnlinePlayer>? Loaded;

    // Must be called on the main thread.
    public void Load(
        OnlinePlayer player,
        AvatarConfig avatarConfig,
        Action<Action> postIfCurrent
    )
    {
        string sid = MiaoNetEmojiRegistry.GetAvatarEmojiId(player.ID);
        if (string.IsNullOrEmpty(player.Info.AvatarUrl))
        {
            RegisterAvatar(sid, GFX.Gui["miaonet/default_avatar"], avatarConfig);
            return;
        }

        // Register synchronously before any message created in the same PlayerJoined dispatch
        // caches a layout that would otherwise measure the literal emoji token.
        RegisterAvatar(sid, GFX.Gui["miaonet/placeholder_avatar"], avatarConfig);
        _ = LoadAsync(sid, player, avatarConfig, postIfCurrent);
    }

    public static void Unload() => MiaoNetEmojiRegistry.UnregisterAvatars();

    private async Task LoadAsync(
        string sid,
        OnlinePlayer player,
        AvatarConfig avatarConfig,
        Action<Action> postIfCurrent
    )
    {
        PlayerInfo playerInfo = player.Info;
        int playerID = player.ID;
        try
        {
#if !USE_CELEMIAO_AUTH
            const string PortraitPrefix = "mn_atlases://";
            if (playerInfo.AvatarUrl.StartsWith(PortraitPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string portraitPath = playerInfo.AvatarUrl[PortraitPrefix.Length..];
                postIfCurrent(() =>
                {
                    if (GFX.Portraits.Has(portraitPath))
                    {
                        RegisterAvatar(sid, GFX.Portraits[portraitPath], avatarConfig);
                        player.AvatarPortraitPath = portraitPath;
                        Loaded?.Invoke(player);
                    }
                    else
                    {
                        Logger.Warn(LT.MiaoNetAvatar, $"Portrait texture \"{portraitPath}\" does not exist for player {playerInfo.DisplayName}.");
                        RegisterAvatar(sid, GFX.Gui["miaonet/missing_avatar"], avatarConfig);
                    }
                });
                return;
            }
#endif

            if (!Uri.TryCreate(playerInfo.AvatarUrl, UriKind.Absolute, out Uri? uri))
            {
                Logger.Warn(LT.MiaoNetAvatar, $"Invalid avatar URL for player {playerID}.");
                postIfCurrent(() => RegisterAvatar(sid, GFX.Gui["miaonet/missing_avatar"], avatarConfig));
                return;
            }

            string avatarPath = await AvatarManager.GetAsync(uri).ConfigureAwait(false);

            postIfCurrent(() =>
            {
                VirtualTexture? avatarTexture = null;
                try
                {
                    avatarTexture = VirtualContent.CreateTexture(avatarPath);
                    RegisterAvatar(sid, new MTexture(avatarTexture), avatarConfig, avatarTexture);
                }
                catch (Exception e)
                {
                    avatarTexture?.Dispose();
                    Logger.Warn(LT.MiaoNetAvatar, $"Failed to create an avatar texture for player {playerID} ({e.GetType().Name}).");
                    RegisterAvatar(sid, GFX.Gui["miaonet/missing_avatar"], avatarConfig);
                    return;
                }

                player.AvatarPath = avatarPath;
                Loaded?.Invoke(player);
            });
        }
        catch (Exception e)
        {
            Logger.Warn(LT.MiaoNetAvatar, $"Failed to prepare the avatar for player {playerID} ({e.GetType().Name}).");
            postIfCurrent(() => RegisterAvatar(sid, GFX.Gui["miaonet/missing_avatar"], avatarConfig));
        }
    }

    private static void RegisterAvatar(
        string sid,
        MTexture source,
        AvatarConfig avatarConfig,
        VirtualTexture? ownedSource = null
    )
    {
        if (avatarConfig.Shape == AvatarShape.Rectangle)
        {
            MiaoNetEmojiRegistry.RegisterAvatar(sid, source, ownedSource);
            return;
        }

        VirtualTexture shapedTexture = AvatarTextureProcessor.CreateShapedTexture(source, avatarConfig.Shape);
        bool registered = false;
        try
        {
            MiaoNetEmojiRegistry.RegisterAvatar(sid, new MTexture(shapedTexture), shapedTexture);
            registered = true;
            ownedSource?.Dispose();
        }
        finally
        {
            if (!registered)
                shapedTexture.Dispose();
        }
    }
}
