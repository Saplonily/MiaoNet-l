using System.Runtime.CompilerServices;
using Celeste.Mod.ChatInputBox;

namespace Celeste.Mod.MiaoNet;

public static class MiaoNetFont
{
    private const MethodImplOptions MioAI = MethodImplOptions.AggressiveInlining;

    public static PixelFont ENZhsFont { get; }

    public static float ENZhsBaseSize { get; }

    public static PixelFontSize ENZhsFontSize => ENZhsFont.Get(ENZhsBaseSize);

    public static int ENZhsLineHeight => ENZhsFontSize.LineHeight;

    static MiaoNetFont()
    {
        Language langEN = Dialog.Languages["english"];
        Language langZhs = Dialog.Languages["schinese"];
        ENZhsBaseSize = langEN.FontFaceSize;
        ENZhsFont = SimpleMergeFont(langEN.Font, Fonts.Load(langZhs.FontFace));
    }

    private static PixelFont SimpleMergeFont(PixelFont first, PixelFont second)
    {
        PixelFont font = new("MiaoNetFont");
        // The game owns both sets of textures; keep the Chinese face loaded across language changes.
        foreach (var size in second.Sizes)
        {
            PixelFontSize sizeClone = new()
            {
                LineHeight = size.LineHeight,
                Outline = size.Outline,
                Size = size.Size
            };
            sizeClone.Characters = new(size.Characters);
            font.Sizes.Add(sizeClone);
        }
        foreach (var size in first.Sizes)
        {
            var pixelFontSize = font.Sizes.FirstOrDefault(s => s.Size == size.Size);
            if (pixelFontSize is null)
                continue;
            foreach (var pair in size.Characters)
                pixelFontSize.Characters[pair.Key] = pair.Value;
        }
        return font;
    }

    private const char FirstAvatar = '\uE000';
    private const char LastAvatar = '\uF8FF';
    private const float AvatarSize = 64f;
    private static readonly Dictionary<int, string> avatarText = new();
    private static readonly List<MTexture> avatars = [];

    public static string GetAvatarText(int playerID)
    {
        if (avatarText.TryGetValue(playerID, out string? text))
            return text;
        if (avatars.Count > LastAvatar - FirstAvatar)
            return string.Empty;

        // Reserve the same width before and after the download, including in cached chat lines.
        text = ((char)(FirstAvatar + avatars.Count)).ToString();
        avatarText.Add(playerID, text);
        avatars.Add(GFX.Gui["miaonet/default_avatar"]);
        return text;
    }

    public static void SetAvatar(int playerID, MTexture texture)
    {
        string text = GetAvatarText(playerID);
        if (text.Length == 0)
        {
            ReleaseAvatar(texture);
            return;
        }
        int index = text[0] - FirstAvatar;
        if (avatars[index] != texture)
        {
            ReleaseAvatar(avatars[index]);
            avatars[index] = texture;
        }
    }

    public static void ClearAvatars()
    {
        foreach (var texture in avatars)
            ReleaseAvatar(texture);
        avatars.Clear();
        avatarText.Clear();
    }

    private static void ReleaseAvatar(MTexture texture)
    {
        if (!GFX.Gui.Sources.Contains(texture.Texture))
            texture.Unload();
    }

    private static int FindAvatar(ReadOnlySpan<char> text)
        => avatars.Count == 0 ? -1 : text.IndexOfAnyInRange(FirstAvatar, (char)(FirstAvatar + avatars.Count - 1));

    private static void DrawAvatar(char token, Vector2 position, Vector2 scale, float alpha)
    {
        var texture = avatars[token - FirstAvatar];
        Vector2 center = position + new Vector2(AvatarSize, ENZhsLineHeight) * scale * 0.5f;
        texture.DrawCentered(center, Color.White * alpha, scale * (AvatarSize / Math.Max(texture.Width, texture.Height)));
    }

    public static void Draw(string text, Vector2 position, Vector2 justify, Vector2 scale, Color color)
        => DrawOutline(text, position, justify, scale, color, 0f, Color.Transparent);

    public static void DrawOutline(
        string text, Vector2 position,
        Vector2 justify, Vector2 scale,
        Color color,
        float stroke, Color strokeColor
    )
    {
        float alpha = color.A / 255f;
        int index = FindAvatar(text);
        if (index < 0)
        {
            ENZhsFont.DrawOutline(ENZhsBaseSize, text, position, justify, scale, color, stroke, strokeColor * (alpha * alpha * alpha));
            return;
        }
        if (text.Contains('\n', StringComparison.Ordinal))
        {
            position.Y -= ENZhsFontSize.HeightOf(text) * justify.Y * scale.Y;
            foreach (string line in text.Split('\n'))
            {
                DrawOutline(line, position, new(justify.X, 0f), scale, color, stroke, strokeColor);
                position.Y += ENZhsLineHeight * scale.Y;
            }
            return;
        }
        if (justify != Vector2.Zero)
            position -= Measure(text) * justify * scale;
        int start = 0;
        while (index >= 0)
        {
            int end = start + index;
            if (end != start)
            {
                string run = text[start..end];
                DrawOutline(run, position, Vector2.Zero, scale, color, stroke, strokeColor);
                position.X += Measure(run).X * scale.X;
            }
            DrawAvatar(text[end], position, scale, alpha);
            position.X += AvatarSize * scale.X;
            start = end + 1;
            index = FindAvatar(text.AsSpan(start));
        }
        if (start < text.Length)
            DrawOutline(text[start..], position, Vector2.Zero, scale, color, stroke, strokeColor);
    }

    [MethodImpl(MioAI)]
    public static void DrawOutline(
        string text, Vector2 position,
        Vector2 justify, Vector2 scale,
        Color color
    )
        => DrawOutline(text, position, justify, scale, color, 2f, Color.Black);

    [MethodImpl(MioAI)]
    public static void DrawOutline(string text, Vector2 position, Color color)
        => DrawOutline(text, position, Vector2.Zero, Vector2.One, color);

    [MethodImpl(MioAI)]
    public static void DrawOutlineBottomCentered(string text, Vector2 position, Vector2 scale, Color color)
        => DrawOutline(text, position, new Vector2(0.5f, 1.0f), scale, color);

    public static Vector2 Measure(string text)
    {
        int index = FindAvatar(text);
        if (index < 0)
            return ENZhsFontSize.Measure(text);
        if (text.Contains('\n', StringComparison.Ordinal))
            return new(text.Split('\n').Max(line => Measure(line).X), ENZhsFontSize.HeightOf(text));

        Vector2 size = ENZhsFontSize.Measure(text);
        ReadOnlySpan<char> remaining = text;
        while (index >= 0)
        {
            size.X += AvatarSize;
            remaining = remaining[(index + 1)..];
            index = FindAvatar(remaining);
        }
        return size;
    }

    [MethodImpl(MioAI)]
    public static bool CanRender(int character)
        => ENZhsFontSize.Characters.ContainsKey(character);

    internal static void DrawName(
        PlayerName name, Vector2 position, Vector2 justify, Vector2 scale, float alpha = 1f, bool outline = false)
    {
        if (alpha <= 0f)
            return;
        if (FindAvatar(name.Avatar) == 0)
        {
            if (justify != Vector2.Zero)
                position -= Measure(name.FullText) * justify * scale;
            DrawAvatar(name.Avatar[0], position, scale, alpha);
            position.X += Measure(name.Avatar).X * scale.X;
            justify = Vector2.Zero;
        }
        if (name.Gradient is not null && GradientNameRenderer.TryDraw(name, position, justify, scale, alpha, outline))
            return;

        if (outline)
            DrawOutline(name.Text, position, justify, scale, name.Color * alpha);
        else
            Draw(name.Text, position, justify, scale, name.Color * alpha);
    }

    public static void Draw(ChatText text, Vector2 position, float yJustify, Vector2 scale, float alpha)
    {
        float curX = position.X;
        float curY = position.Y;


        foreach (var seg in text.Segments)
        {
            Vector2 size = Measure(seg.Text);
            size *= scale;

            if (seg.Decoration is PlayerName name)
            {
                DrawName(name, new(curX, curY), new(0f, yJustify), scale, alpha, seg.Style.HasFlag(ChatTextStyle.Outline));
            }
            else if (!seg.Style.HasFlag(ChatTextStyle.Outline))
            {
                Draw(
                    seg.Text,
                    new Vector2(curX, curY),
                    new Vector2(0f, yJustify),
                    scale,
                    seg.Color * alpha
                );
            }
            else
            {
                DrawOutline(
                    seg.Text,
                    new Vector2(curX, curY),
                    new Vector2(0f, yJustify),
                    scale,
                    seg.Color * alpha
                );
            }

            if (seg.Style.HasFlag(ChatTextStyle.Underscore))
            {
                float lineHeight = ENZhsLineHeight * scale.Y;
                float thinkness = Math.Max(2f, scale.Y * 4f * lineHeight / 96f);

                float yOffset = size.Y * (1f - yJustify);
                Monocle.Draw.Line(
                    new Vector2(curX, curY + yOffset),
                    new Vector2(curX + size.X, curY + yOffset),
                    seg.Color * alpha,
                    thinkness
                );
            }

            if (seg.Style.HasFlag(ChatTextStyle.Strikethrough))
            {
                float lineHeight = ENZhsLineHeight * scale.Y;
                float thinkness = Math.Max(2f, scale.Y * 4f * lineHeight / 96f);

                float yOffset = size.Y * (1f - yJustify) - size.Y / 2f;
                Monocle.Draw.Line(
                    new Vector2(curX, curY + yOffset),
                    new Vector2(curX + size.X, curY + yOffset),
                    seg.Color * alpha,
                    thinkness
                );
            }

            curX += size.X;
        }
    }

    public static float Measure(ChatText text)
    {
        float width = 0f;
        foreach (var seg in text.Segments)
            width += Measure(seg.Text).X;
        return width;
    }
}
