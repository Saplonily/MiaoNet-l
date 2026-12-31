using Microsoft.Xna.Framework.Graphics;

namespace Celeste.Mod.MiaoNet;

public static class MiaoNetGraphics
{
    public static Effect RadialAlphaMaskEffect { get; private set; } = null!;

    public static void LoadContent()
    {
        const string prefix = "Content/Graphics/Atlases/Gui/";
        foreach (var name in typeof(MiaoNetModule).Assembly.GetManifestResourceNames())
        {
            if (!name.EndsWith(".png", StringComparison.Ordinal))
                continue;
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                LoadTexture(GFX.Gui, name[prefix.Length..^4], name);
            else if (name.StartsWith("Content/Fonts/", StringComparison.Ordinal))
                LoadTexture(FontPages, Path.GetFileNameWithoutExtension(name), name);
        }

        RadialAlphaMaskEffect?.Dispose();
        RadialAlphaMaskEffect = new Effect(Engine.Graphics.GraphicsDevice,
            MiaoNetResources.ReadBytes("Content/Effects/MiaoNet/RadialAlphaMask.cso"));
    }

    internal static Atlas FontPages { get; } = new() { Sources = [] };

    private static void LoadTexture(Atlas atlas, string key, string name)
    {
        using var stream = MiaoNetResources.Open(name);
        Texture2D.TextureDataFromStreamEXT(stream, out int width, out int height, out byte[] pixels);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            pixels[i] = (byte)(pixels[i] * alpha / 255);
            pixels[i + 1] = (byte)(pixels[i + 1] * alpha / 255);
            pixels[i + 2] = (byte)(pixels[i + 2] * alpha / 255);
        }
        if (!atlas.Has(key))
        {
            var texture = VirtualContent.CreateTexture(key, width, height, Color.Transparent);
            atlas.Sources.Add(texture);
            atlas[key] = new MTexture(texture) { AtlasPath = key };
        }
        atlas[key].Texture.Texture.SetData(pixels);
    }
}
