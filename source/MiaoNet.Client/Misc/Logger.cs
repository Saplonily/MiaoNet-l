using System.Diagnostics;

namespace Celeste.Mod.MiaoNet;

internal static class Logger
{
    [Conditional("DEBUG")]
    public static void Debug(string tag, string message) => Console.WriteLine($"[{tag}] {message}");
    public static void Info(string tag, string message) => Console.WriteLine($"[{tag}] {message}");
    public static void Warn(string tag, string message) => Console.Error.WriteLine($"[{tag}] Warning: {message}");
    public static void Error(string tag, string message) => Console.Error.WriteLine($"[{tag}] Error: {message}");
    public static void LogDetailed(Exception exception, string tag = LT.MiaoNet) => Error(tag, exception.ToString());
}
