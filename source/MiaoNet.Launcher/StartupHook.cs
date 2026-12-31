using System.Runtime.CompilerServices;
using System.Runtime.Loader;

internal static class StartupHook
{
    public static void Initialize()
    {
        string launcher = typeof(StartupHook).Assembly.Location;
        string[] hooks = Environment.GetEnvironmentVariable("DOTNET_STARTUP_HOOKS")!.Split(Path.PathSeparator);
        Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", hooks.Length == 1 ? null : string.Join(Path.PathSeparator, hooks[..^1]));

        var resolver = new AssemblyDependencyResolver(launcher);
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string? path = resolver.ResolveAssemblyToPath(name);
            return path is null ? null : context.LoadFromAssemblyPath(path);
        };
        Install();
    }

    // Resolve the client assembly only after the resolver has been installed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Install() => Celeste.Mod.MiaoNet.MiaoNetModule.Install();
}
