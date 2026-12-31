using System.Diagnostics.CodeAnalysis;
using Microsoft.Xna.Framework.Input;

namespace Celeste.Mod.MiaoNet;

internal sealed class ChatInputBox
{
    private readonly ChatCompletionProvider completionProvider;
    private readonly TextInputControl inputControl = new();
    private List<Completion>? completions;

    private static readonly VirtualButton upButton;
    private static readonly VirtualButton downButton;

    private int selectedCompletionIndex = -1;

    private bool suppressCompletions;

    public string Text => inputControl.Text;

    public event Action? EmptyTabPressed;

    [MemberNotNullWhen(true, nameof(completions))]
    public bool HasCompletions => completions is { Count: > 0 };

    public int MaxTextLength
    {
        get => inputControl.MaxTextLength;
        set => inputControl.MaxTextLength = value;
    }

    static ChatInputBox()
    {
        upButton = new(new Binding() { Keyboard = [Keys.Up] }, Input.Gamepad, 0f, 0.4f);
        upButton.SetRepeat(0.4f, 0.05f);

        downButton = new(new Binding() { Keyboard = [Keys.Down] }, Input.Gamepad, 0f, 0.4f);
        downButton.SetRepeat(0.4f, 0.05f);
    }

    public ChatInputBox(ChatCompletionProvider completionProvider)
    {
        this.completionProvider = completionProvider;
        inputControl.TextOrCaretChanged += OnTextOrCaretChanged;
    }

    private void OnTextOrCaretChanged()
    {
        if (suppressCompletions)
        {
            suppressCompletions = false;
            completions = null;
            selectedCompletionIndex = -1;
            return;
        }
        completions = completionProvider.GetCompletions(inputControl.TextBeforeCaret)?.ToList();
        selectedCompletionIndex = -1;
    }

    public void Activate()
    {
        inputControl.Activate();
    }

    public void Deactivate()
    {
        inputControl.Deactivate();
        inputControl.Clear();
        selectedCompletionIndex = -1;
    }

    public void SetInputPaused(bool paused)
    {
        inputControl.SetInputPaused(paused);
    }

    public void SetText(string text)
    {
        inputControl.SetText(text);
    }

    public void Update()
    {
        if (inputControl.IsInputPaused)
            return;

        if (upButton.Pressed)
        {
            if (HasCompletions)
            {
                upButton.ConsumePress();
                if (selectedCompletionIndex == -1)
                {
                    selectedCompletionIndex = completions.Count - 1;
                }
                else
                {
                    selectedCompletionIndex--;
                    if (selectedCompletionIndex == -1)
                        selectedCompletionIndex = completions.Count - 1;
                }
            }
        }
        else if (downButton.Pressed)
        {
            if (HasCompletions)
            {
                downButton.ConsumePress();
                if (selectedCompletionIndex == -1)
                {
                    selectedCompletionIndex = 0;
                }
                else
                {
                    selectedCompletionIndex++;
                    selectedCompletionIndex %= completions.Count;
                }
            }
        }
        else if (MInput.Keyboard.Pressed(Keys.Tab))
        {
            if (Text.Length == 0 && !HasCompletions && !inputControl.HasImeComposition
                && !MInput.Keyboard.Check(Keys.LeftShift) && !MInput.Keyboard.Check(Keys.RightShift))
            {
                EmptyTabPressed?.Invoke();
            }
            else if (HasCompletions && (completions.Count == 1 || selectedCompletionIndex != -1))
            {
                Completion selected = completions[selectedCompletionIndex == -1 ? 0 : selectedCompletionIndex];
                bool keepMenuClosed = selected.ShouldCloseMenu || !inputControl.TextAfterCaret.All(char.IsWhiteSpace);
                if (keepMenuClosed)
                    SetSuppressCompletions();
                ApplyCompletion(selected);
            }
        }

        bool shiftPressed = MInput.Keyboard.CurrentState.IsKeyDown(Keys.LeftShift) ||
            MInput.Keyboard.CurrentState.IsKeyDown(Keys.RightShift);
        inputControl.Update(allowCaretMovement: !shiftPressed);
    }

    private void ApplyCompletion(Completion completion)
    {
        string afterCaret = inputControl.TextAfterCaret;
        bool sameSeparator = afterCaret.Length > 0 && afterCaret[0] == completion.Separator;
        bool whitespaceSeparator = afterCaret.Length > 0 &&
            char.IsWhiteSpace(completion.Separator) && char.IsWhiteSpace(afterCaret[0]);
        bool separatorExists = sameSeparator || whitespaceSeparator;

        string inserted = separatorExists ? completion.Content : completion.Content + completion.Separator;
        int available = Math.Max(0, MaxTextLength - (Text.Length - completion.Remove));
        if (inserted.Length > available)
            inserted = inserted[..available];

        int start = inputControl.CaretPosition - completion.Remove;
        int caretPosition = start + inserted.Length + (separatorExists ? 1 : 0);
        inputControl.ReplaceRange(start, completion.Remove, inserted, caretPosition);
    }

    // any better ways?
    public void SetSuppressCompletions()
    {
        suppressCompletions = true;
    }

    public void Render(ChatUILayout layout, string? prefix, Color prefixColor)
    {
        const float Margin = ChatUILayout.Margin;
        const float Padding = ChatUILayout.Padding;

        Vector2 baseLoc = new Vector2(Margin, layout.InputBoxBottom);
        Vector2 textBaseLoc = baseLoc + new Vector2(Padding, -Padding);

        float scale = layout.Scale;
        float lineHeight = layout.LineHeight;
        float height = layout.InputBoxHeight;
        Vector2 backgroundPos = baseLoc - Vector2.UnitY * height;
        MiaoNetBlur.DrawBackgroundRect(
            backgroundPos.X, backgroundPos.Y,
            Engine.Width - 2 * Margin, height,
            Color.Black * (0x7f / 255f)
        );

        if (!string.IsNullOrEmpty(prefix))
        {
            MiaoNetFont.Draw(prefix, textBaseLoc, Vector2.UnitY, Vector2.One * scale, prefixColor);
            textBaseLoc.X += MiaoNetFont.Measure(prefix).X * scale + Padding;
        }

        Rectangle textBounds = new(
            (int)textBaseLoc.X,
            (int)(baseLoc.Y - Padding - lineHeight),
            Math.Max(0, (int)(Engine.Width - Margin - textBaseLoc.X)),
            (int)lineHeight
        );
        inputControl.Render(scale, textBounds);

        /*
         *  +--------------------------------------------------+  <- HollowRect: 1px white border
         *  |  ==============================================  |  <- top highlight, 1px, inset 8px per side
         *  |                                                  |
         *  |  +--------------------------------------------+  |  <- selected row fill (inset 4px x, 2px y)
         *  |  #  completion i (selected)                   |  |     # = 2px accent bar, inset 2px vertically
         *  |  ----------------------------------------------  |  <- 1px separator above unselected rows
         *  |    completion i + 1                              |
         *  |    completion i + 2                              |
         *  |                                                  |
         *  +--------------------------------------------------+
         *  ^ 2px accent bar along the left edge, from cY + 1 to cY + cH - 1
         *  A black shadow rect offset by (+2, +3) sits behind the panel.
         */
        if (!inputControl.IsInputPaused && HasCompletions)
        {
            const float CompletionsPaddingX = 12f;
            const float CompletionsPaddingY = 4f;
            const float CompletionsRowPaddingY = 4f;
            Vector2 cBaseLoc = textBaseLoc + new Vector2(inputControl.CaretOffset, -lineHeight - Padding);
            float width = 0f;
            float rowHeight = lineHeight + 2 * CompletionsRowPaddingY;
            float totalHeight = rowHeight * completions.Count;
            foreach (var item in completions)
            {
                Vector2 size = MiaoNetFont.Measure(item.Display) * scale;
                width = Math.Max(width, size.X);
            }
            float cX = cBaseLoc.X;
            float cY = cBaseLoc.Y - totalHeight - CompletionsPaddingY * 2f;
            float cW = width + CompletionsPaddingX * 2f;
            float cH = totalHeight + CompletionsPaddingY * 2f;
            Color accentColor = new Color(120, 192, 255);

            Draw.Rect(cX + 2f, cY + 3f, cW, cH, Color.Black * 0.28f);
            MiaoNetBlur.DrawBackgroundRect(cX, cY, cW, cH, new Color(8, 12, 20) * 0.78f);
            Draw.Rect(cX + 8f, cY + 1f, cW - 16f, 1f, Color.White * 0.14f);
            Draw.HollowRect(cX, cY, cW, cH, Color.White * 0.11f);
            Draw.Rect(cX, cY + 1f, 2f, cH - 2f, accentColor * 0.9f);

            float textX = cX + CompletionsPaddingX;
            for (int i = completions.Count - 1; i >= 0; i--)
            {
                float rowTop = cY + CompletionsPaddingY + i * rowHeight;
                float baseline = rowTop + (rowHeight + lineHeight) * 0.5f;
                bool selected = i == selectedCompletionIndex;
                Color c = selected ? Color.White : Color.White * 0.76f;
                if (selected)
                {
                    float sX = cX + 4f;
                    float sY = rowTop + 2f;
                    float sW = cW - 8f;
                    float sH = rowHeight - 4f;
                    Draw.Rect(sX, sY, sW, sH, accentColor * 0.18f);
                    Draw.Rect(sX, sY + 2f, 2f, sH - 4f, accentColor);
                }
                else if (i > 0)
                {
                    Draw.Rect(textX, rowTop, cW - CompletionsPaddingX * 2f, 1f, Color.White * 0.03f);
                }
                MiaoNetFont.Draw(completions[i].Display, new Vector2(textX, baseline), Vector2.UnitY, Vector2.One * scale, c);
            }
        }
    }
}
