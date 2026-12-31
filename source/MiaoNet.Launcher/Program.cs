using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

#if DEBUG
string root = Path.GetFullPath(args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("CELESTE_ROOT_PATH")
    ?? @"C:\Program Files (x86)\Steam\steamapps\common\Celeste");
args = args.Skip(1).ToArray();
#else
string root = Path.GetFullPath("..", AppContext.BaseDirectory);
#endif

string assembly = Path.Combine(root, "Celeste.dll");
foreach (string file in new[] { "Celeste.exe", "Celeste.dll", "FNA.dll" })
{
    if (!File.Exists(Path.Combine(root, file)))
        return Fail($"在以下目录找不到 {file}：\n{root}\n\n请将 MiaoNet-WE 文件夹放在原版 Celeste.exe 旁边。");
}

Version expected = new(1, 5, 0, 0);
try
{
    Version? actual = AssemblyName.GetAssemblyName(assembly).Version;
    if (actual != expected)
        return Fail($"需要原版 Celeste {expected}，检测到的版本为 {actual}。\n{assembly}");
}
catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException)
{
    return Fail($"无法读取游戏版本：{assembly}\n{ex.Message}");
}

// The bundled Windows host embeds the JIT. MonoMod needs the shared runtime's clrjit.dll.
ProcessStartInfo start = new("dotnet") { WorkingDirectory = root, UseShellExecute = false };
string launcher = typeof(StartupHook).Assembly.Location;
start.ArgumentList.Add("exec");
start.ArgumentList.Add("--runtimeconfig");
start.ArgumentList.Add(Path.ChangeExtension(launcher, "runtimeconfig.json"));
start.ArgumentList.Add(assembly);
foreach (string argument in args)
    start.ArgumentList.Add(argument);

start.Environment["SteamAppId"] = "504230";
string? existing = Environment.GetEnvironmentVariable("DOTNET_STARTUP_HOOKS");
start.Environment["DOTNET_STARTUP_HOOKS"] = string.IsNullOrEmpty(existing) ? launcher : existing + Path.PathSeparator + launcher;
try
{
    using Process game = Process.Start(start)!;
    game.WaitForExit();
    return game.ExitCode;
}
catch (System.ComponentModel.Win32Exception ex)
{
    return Fail($"无法启动游戏，请确认已安装 .NET 10 x64 运行时。\n{ex.Message}");
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    if (OperatingSystem.IsWindows() && !Console.IsErrorRedirected)
        MessageBoxW(0, message, "MiaoNet-WE", 0x10);
    return 1;
}

[DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
static extern int MessageBoxW(nint window, string text, string caption, uint type);
