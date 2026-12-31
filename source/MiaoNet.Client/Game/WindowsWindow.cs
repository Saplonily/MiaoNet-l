using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Celeste.Mod.MiaoNet;

[SupportedOSPlatform("windows")]
internal static partial class WindowsWindow
{
    private const int PerMonitorAwareV2 = -4;
    private const uint SetWindowIcon = 0x0080;

    public static void EnableHighDpi()
    {
        if (!SetProcessDpiAwarenessContext(PerMonitorAwareV2))
            SetThreadDpiAwarenessContext(PerMonitorAwareV2);
    }

    public static void SetIcon(nint sdlWindow)
    {
        uint properties = SDL_GetWindowProperties(sdlWindow);
        nint hwnd = SDL_GetPointerProperty(properties, "SDL.window.win32.hwnd", 0);
        string executable = Path.Combine(AppContext.BaseDirectory, "Celeste.exe");
        if (hwnd == 0 || ExtractIconExW(executable, 0, out nint large, out nint small, 1) == 0)
            return;

        SendMessageW(hwnd, SetWindowIcon, 1, large);
        SendMessageW(hwnd, SetWindowIcon, 0, small);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            DestroyIcon(large);
            DestroyIcon(small);
        };
    }

    [DllImport("user32")]
    private static extern bool SetProcessDpiAwarenessContext(nint context);

    [DllImport("user32")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("SDL3")]
    private static extern uint SDL_GetWindowProperties(nint window);

    [LibraryImport("SDL3", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint SDL_GetPointerProperty(uint properties, string name, nint defaultValue);

    [DllImport("shell32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint ExtractIconExW(string file, int index, out nint large, out nint small, uint count);

    [DllImport("user32")]
    private static extern nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);

    [DllImport("user32")]
    private static extern bool DestroyIcon(nint icon);
}
