using YamlDotNet.Serialization;
using Microsoft.Xna.Framework.Input;

namespace Celeste.Mod.MiaoNet;

public sealed class ButtonBinding
{
    [YamlIgnore] public Binding Binding { get; } = new();
    [YamlIgnore] public VirtualButton Button { get; set; } = null!;

    [YamlMember(Alias = "Keys")]
    public List<Keys> Keyboard
    {
        get => Binding.Keyboard;
        set => Binding.Keyboard = value;
    }

    public List<string> MouseButtons { get; set; } = [];

    [YamlMember(Alias = "Buttons")]
    public List<Buttons> Controller
    {
        get => Binding.Controller;
        set => Binding.Controller = value;
    }

    [YamlIgnore] public bool Check => Button.Check;

    [YamlIgnore]
    public bool Pressed
    {
        get
        {
            if (!Button.Pressed)
                return false;
            Button.ConsumeBuffer();
            return true;
        }
    }

    public ButtonBinding() { }

    public ButtonBinding(Buttons button, Keys key)
    {
        if (button != 0)
            Controller.Add(button);
        if (key != Keys.None)
            Keyboard.Add(key);
    }

    public void ConsumePress() => Button.ConsumePress();
}
