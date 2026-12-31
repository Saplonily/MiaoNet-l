using System.Collections.Immutable;
using System.Globalization;
using MiaoNet.Shared;

namespace Celeste.Mod.MiaoNet;

public sealed class BakedEmoteData
{
    private readonly int fps;
    private readonly bool loop;
    private readonly ImmutableArray<MTexture> textures;

    public BakedEmoteData(EmoteData emote)
    {
        fps = emote.Fps;
        loop = emote.Loop;
        textures = BakeTextures(emote);
    }

    public MTexture Sample(float time)
    {
        int index = (int)(time * fps);
        index = loop ? index % textures.Length : Math.Min(index, textures.Length - 1);
        return textures[index];
    }

    private static ImmutableArray<MTexture> BakeTextures(EmoteData emote)
    {
        var builder = ImmutableArray.CreateBuilder<MTexture>(emote.Frames.Count);

        Atlas atlas = emote.Category switch
        {
            EmoteAtlasCategory.Gameplay => GFX.Game,
            EmoteAtlasCategory.Gui => GFX.Gui,
            EmoteAtlasCategory.Portrait => GFX.Portraits,
            _ => throw new ArgumentException(SR.AtlasCategoryNotFound, nameof(emote))
        };

        foreach (var frame in emote.Frames)
        {
            string fullFrameName = $"{emote.Prefix}{frame}";
            var frames = atlas.GetAtlasSubtextures(fullFrameName);
            if (frames.Count > 0)
                builder.AddRange(frames);
            else if (atlas.Has(fullFrameName))
            {
                builder.Add(atlas[fullFrameName]);
            }
            else
            {
                builder.Add(GFX.Gui["miaonet/missing_avatar"]);
                Logger.Warn(LT.MiaoNetEmoteData, string.Format(CultureInfo.InvariantCulture, SR.FrameNotFound, fullFrameName));
                continue;
            }
        }

        if (builder.Count != 0)
            return builder.DrainToImmutable();
        else
            return [GFX.Gui["miaonet/missing_avatar"]];
    }
}
