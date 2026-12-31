using MiaoNet.Shared;

namespace Celeste.Mod.MiaoNet;

/// <summary>头像单独保留原色，头衔和昵称共享一条渐变。聊天记录只持有创建时的文字与配色。</summary>
internal sealed class PlayerName
{
    internal string Text { get; }
    internal string Avatar { get; }
    internal string FullText { get; }
    internal Color Color { get; }
    internal NameGradient? Gradient { get; }

    internal PlayerName(PlayerInfo info, string avatar)
        : this(info.DisplayName, avatar, info.Color, info.Gradient)
    {
    }

    private PlayerName(string text, string avatar, Color color, NameGradient? gradient)
    {
        Text = text;
        Avatar = avatar;
        FullText = avatar + text;
        Color = color;
        Gradient = gradient;
    }

    internal ChatTextSegment AsSegment(ChatTextStyle style = ChatTextStyle.None)
        => new(style, Color, FullText) { Decoration = Gradient is null ? null : this };

    // Emoji expansion changes the avatar's length before wrapping computes offsets.
    internal PlayerName Prepare(Func<string, string> prepare)
    {
        string text = prepare(Text);
        string avatar = Avatar.Length == 0 ? Avatar : prepare(Avatar);
        return text == Text && avatar == Avatar ? this : new(text, avatar, Color, Gradient);
    }

    internal PlayerName Slice(int start, string value)
    {
        int avatarLength = Math.Clamp(Avatar.Length - start, 0, value.Length);
        return new(value[avatarLength..], value[..avatarLength], Color, Gradient);
    }
}
