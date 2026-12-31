using System.Diagnostics;

namespace Celeste.Mod.MiaoNet;

[DebuggerDisplay("{Text}")]
public readonly struct ChatTextSegment
{
    public ChatTextStyle Style { get; }

    public Color Color { get; }

    public string Text { get; }

    internal PlayerName? Decoration { get; init; }

    public ChatTextSegment(Color color, string text)
    {
        Style = ChatTextStyle.None;
        Color = color;
        Text = text;
    }

    public ChatTextSegment(ChatTextStyle style, Color color, string text)
    {
        Style = style;
        Color = color;
        Text = text;
    }

    internal ChatTextSegment Prepare(Func<string, string> prepare)
        => Decoration is null ? new(Style, Color, prepare(Text)) : Decoration.Prepare(prepare).AsSegment(Style);

    internal ChatTextSegment Slice(int start, string value)
    {
        if (value.Length == Text.Length)
            return this;
        return Decoration is null ? new(Style, Color, value) : Decoration.Slice(start, value).AsSegment(Style);
    }
}
