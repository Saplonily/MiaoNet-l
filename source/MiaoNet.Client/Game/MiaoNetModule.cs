using System.Diagnostics;
using System.Reflection;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using FMOD.Studio;
using MiaoNet.Shared;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using MonoMod.Utils;

namespace Celeste.Mod.MiaoNet;

public sealed class MiaoNetModule
{
    private MiaoNetContext? miaoNetContext;

    private static bool seenOverworld;

    public static MiaoNetModule Instance { get; } = new();
    public static MiaoNetModuleSettings Settings { get; private set; } = null!;
    private static readonly string settingsFile = Path.Combine(UserIO.SavePath, "modsettings-MiaoNet.celeste");
    private static readonly IDeserializer deserializer = new DeserializerBuilder().IgnoreUnmatchedProperties().Build();
    private static readonly ISerializer serializer = new SerializerBuilder().Build();
    private static readonly Stack<IDisposable> hooks = new();

    public MiaoNetContext MiaoNetContext => miaoNetContext ??= new();

    // TODO this is ugly
    public static Vector2? NextPlayerSpawnPosition { get; set; }

    // forceFullChange: the player may re-enter a map so we have to re-send full state
    public delegate void PlayerLocationChangedHandler(PlayerLocation location, bool forceFullChange);
    public static event PlayerLocationChangedHandler? PlayerLocationChanged;

    public delegate void PlayerSoundPlayedHandler(string sound, string? param, float value);
    public static event PlayerSoundPlayedHandler? PlayerSoundPlayed;

    public delegate void PlayerDiedHandler(Player player, Vector2 direction);
    public static event PlayerDiedHandler? PlayerDied;

    public delegate void PreviewPlayerRespawnHandler(Player player, Level level, bool fromSL);
    public static event PreviewPlayerRespawnHandler? PreviewPlayerRespawn;

    public static void Install()
    {
        if (OperatingSystem.IsWindows())
            WindowsWindow.EnableHighDpi();
        Instance.LoadSettings();
        HookMethod<Engine>("Initialize", Initialize);
        HookMethod<Celeste>("LoadContent", LoadContent);
        HookMethod<Overworld>(nameof(Overworld.Begin), Overworld_Begin);
        HookMethod<OuiOptions>("ReloadMenu", ReloadOptions);
        HookMethod<Level>(nameof(Level.Begin), Level_Begin);
        HookMethod<Level>(nameof(Level.LoadLevel), Level_LoadLevel);
        HookMethod<Level>(nameof(Level.Update), Level_AfterUpdate);
        HookMethod<Player>(nameof(Player.Added), Player_Added);
        HookMethod<Player>(nameof(Player.Play), Player_Play);
        HookMethod<Player>(nameof(Player.Die), Player_Die);
        HookMethod<PlayerCollider>(nameof(PlayerCollider.Check), PlayerCollider_Check);
        HookMethod<Player>(nameof(Player.TransitionTo), Player_TransitionTo);
        HookMethod<Engine>("OnSceneTransition", OnSceneTransition);
        hooks.Push(new Hook(typeof(Input).GetMethod(nameof(Input.Initialize))!, (Action original) =>
        {
            original();
            Instance.OnInputInitialize();
        }));
        hooks.Push(new Hook(typeof(Input).GetMethod(nameof(Input.Deregister))!, (Action original) =>
        {
            Instance.OnInputDeregister();
            original();
        }));
        HookMethod<LevelExit>(nameof(LevelExit.Begin), LevelExit_Begin);
        Modify<Tracker>(nameof(Tracker.Initialize), IncludeClientTypes);
        Modify<Tracker>("GetSubclasses", IncludeClientTypes);
        Modify<Engine>("Update", Engine_Update);
        Modify<Engine>("RenderCore", Engine_RenderCore);
        Modify<Leader>(nameof(Leader.GainFollower), Leader_GainFollower);
        Modify<LanguageSelectUI>("SetNextLanguage", LanguageSelectUI_SetNextLanguage);
        Modify<Level>(nameof(Level.Pause), Level_Pause);
        SpriteIDTracker.Load();
    }

    private static MethodInfo Method<T>(string name) => typeof(T).GetMethod(name,
        BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        ?? throw new MissingMethodException(typeof(T).FullName, name);

    internal static void HookMethod<T>(string name, Delegate callback) => hooks.Push(new Hook(Method<T>(name), callback));
    private static void Modify<T>(string name, ILContext.Manipulator callback) => hooks.Push(new ILHook(Method<T>(name), callback));

    private static void IncludeClientTypes(ILContext il)
    {
        // Tracker scans the entry assembly both for attributes and for derived types.
        ILCursor cursor = new(il);
        cursor.GotoNext(MoveType.After, instruction => instruction.MatchCallOrCallvirt<Assembly>(nameof(Assembly.GetTypes)));
        Type[] clientTypes = typeof(MiaoNetModule).Assembly.GetTypes()
            .Where(type => typeof(Entity).IsAssignableFrom(type) || typeof(Component).IsAssignableFrom(type)).ToArray();
        cursor.EmitDelegate((Type[] types) => types.Concat(clientTypes).ToArray());
    }

    private static void Initialize(Action<Engine> original, Engine engine)
    {
        original(engine);
        if (OperatingSystem.IsWindows())
            WindowsWindow.SetIcon(engine.Window.Handle);
        foreach (var method in typeof(MiaoNetCommands).GetMethods(BindingFlags.Static | BindingFlags.Public))
            Engine.Commands.ProcessMethod(method);
        Engine.Commands.sorted.Clear();
        Engine.Commands.sorted.AddRange(Engine.Commands.commands.Keys);
        Engine.Commands.sorted.Sort();
        engine.Disposed += OnDisposed;
    }

    private static void OnDisposed(object? sender, EventArgs args)
    {
        Instance.miaoNetContext?.Disconnect();
        ClientRC.Stop();
        GradientNameRenderer.Clear();
        while (hooks.TryPop(out var hook))
            hook.Dispose();
    }

    private static void LoadContent(Action<Celeste> original, Celeste game)
    {
        original(game);
        MiaoNetGraphics.LoadContent();
    }

    public void OnInputInitialize()
    {
        foreach (var item in Settings.GetButtonBindings())
            item.Button = new VirtualButton(item.Binding, Input.Gamepad, 0.08f, 0.2f);
    }

    public void OnInputDeregister()
    {
        foreach (var item in Settings.GetButtonBindings())
            item.Button?.Deregister();
    }

    public void LoadSettings()
    {
        Directory.CreateDirectory(UserIO.SavePath);
        try
        {
            Settings = File.Exists(settingsFile) ? deserializer.Deserialize<MiaoNetModuleSettings>(File.ReadAllText(settingsFile)) ?? new() : new();
        }
        catch (YamlException e)
        {
            Logger.LogDetailed(e);
            Settings = new();
        }
#if DEBUG && !USE_CELEMIAO_AUTH
        if (string.IsNullOrEmpty(Settings.Name))
            Settings.Name = $"Miao{Environment.ProcessId}";
#endif
        try
        {
            LoadEmotes();
        }
        catch (Exception e)
        {
            Logger.Error("MiaoNet", $"Error occurred while loading extra settings.");
            Logger.LogDetailed(e);
        }
    }

    public void SaveSettings()
    {
        try
        {
            File.WriteAllText(settingsFile, serializer.Serialize(Settings));
            SaveEmotes();
        }
        catch (Exception e)
        {
            Logger.Error("MiaoNet", $"Error occurred while saving settings.");
            Logger.LogDetailed(e);
        }
    }

    public void LoadEmotes()
    {
        string path = GetEmotesFilePath();
        if (!File.Exists(path))
            return;
        Settings.Emotes = new(File.ReadAllLines(path));
    }

    private void SaveEmotes()
    {
        File.WriteAllLines(GetEmotesFilePath(), Settings.Emotes);
    }

    private static string GetEmotesFilePath()
        => Path.Combine(UserIO.SavePath, "MiaoNet-Emotes.txt");

    public void OpenEmotesFile()
    {
        string path = GetEmotesFilePath();
        if (!File.Exists(path))
            SaveEmotes();
        Process.Start(new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });
    }

    private static void Level_OnAfterUpdate(Level level)
    {
        foreach (MiaoNetGhost.GhostHair hair in level.Tracker.GetComponents<MiaoNetGhost.GhostHair>().Cast<MiaoNetGhost.GhostHair>())
            hair.AltAfterUpdate();
    }

    // do not dispose schinese textures
    private static void LanguageSelectUI_SetNextLanguage(ILContext il)
    {
        VariableDefinition vdSChineseLang = new VariableDefinition(il.Import(typeof(Language)));
        il.Body.Variables.Add(vdSChineseLang);
        ILCursor cur = new(il);
        cur.EmitDelegate(static () => GradientNameRenderer.Clear());

        cur.GotoNext(
            MoveType.After,
            ins => ins.MatchLdsfld("Celeste.Dialog", "Languages"),
            ins => ins.MatchLdstr("english"),
            ins => ins.MatchCallvirt<Dictionary<string, Language>>("get_Item"),
            ins => ins.MatchStloc1()
        );
        cur.EmitDelegate(static () => Dialog.Languages["schinese"]);
        cur.EmitStloc(vdSChineseLang);
        cur.GotoNext(MoveType.Before, ins => ins.MatchBrfalse(out _));
        cur.EmitLdloc0();
        cur.EmitLdloc(vdSChineseLang);
        cur.EmitDelegate(static (Language lang, Language langZhs) => lang.FontFace != langZhs.FontFace);
        cur.EmitAnd();
    }

    private static void Leader_GainFollower(ILContext il)
    {
        ILCursor cur = new(il);
        cur.EmitLdarg0();
        cur.EmitLdarg1();
        cur.EmitDelegate(static (Leader leader, Follower follower) =>
        {
            if (leader.Entity is Player && follower.Entity is Strawberry { Golden: true })
            {
                var ctx = Instance.miaoNetContext;
                if (ctx is not null && ctx.HasConnection && Settings.PlayerInteractions)
                {
                    ctx.ChatComponent.AddLocalChat(
                        MiaoNetChatText.CreateCommandTip(Dialog.Get("miaonet_interactions_off_on_collecting_golden"))
                    );
                    Settings.PlayerInteractions = false;
                }
            }
        });
    }

    private static void Player_Added(Action<Player, Scene> orig, Player self, Scene scene)
    {
        // The loader adds the first player on its worker thread; Level.Begin publishes that snapshot.
        if (scene == Engine.Scene && scene is Level level)
            PreviewPlayerRespawn?.Invoke(self, level, false);
        orig(self, scene);
        if (NextPlayerSpawnPosition.HasValue)
        {
            self.Position = NextPlayerSpawnPosition.Value;
            NextPlayerSpawnPosition = null;
        }
    }

    private static EventInstance Player_Play(Func<Player, string, string?, float, EventInstance> orig, Player self, string sound, string? param, float value)
    {
        PlayerSoundPlayed?.Invoke(sound, param, value);
        return orig(self, sound, param, value);
    }

    private static bool PlayerCollider_Check(Func<PlayerCollider, Player, bool> orig, PlayerCollider self, Player player)
    {
        if (Instance.miaoNetContext?.MainComponent is { HeldByOthers: true } or { Watching: true })
            return false;
        return orig(self, player);
    }

    private static bool Player_TransitionTo(Func<Player, Vector2, Vector2, bool> orig, Player self, Vector2 target, Vector2 direction)
    {
        if (Instance.miaoNetContext?.MainComponent is { HeldByOthers: true } or { Watching: true })
            return true;
        return orig(self, target, direction);
    }

    private static void Engine_Update(ILContext il)
    {
        ILCursor cur = new(il);

        cur.GotoNext(MoveType.After, ins => ins.MatchCall("Monocle.MInput", "Update"));
        cur.EmitDelegate(static () => Instance.miaoNetContext?.Update());

        // update entities even in freeze frames
        cur.GotoNext(MoveType.After, ins => ins.MatchStsfld<Engine>("FreezeTimer"));
        cur.EmitLdarg0();
        cur.EmitDelegate(static (Engine engine) =>
        {
            if (engine.scene is null)
                return;
            foreach (var entity in engine.scene.Tracker.GetEntities<MiaoNetEntity>())
                entity.Update();
        });

        cur.GotoNext(MoveType.After, ins => ins.MatchCall<Game>("Update"));
        cur.EmitDelegate(static () =>
        {
            var ctx = Instance.miaoNetContext;
            if (ctx is not null && ctx.ChatComponent.Active)
                Engine.Commands.Open = false;
        });
    }

    private static void Engine_RenderCore(ILContext il)
    {
        ILCursor cur = new(il);
        // 入口可能仍绑定上一帧的离屏目标。在本帧设置主目标之后、清屏之前合成名称。
        cur.GotoNext(MoveType.After,
            ins => ins.MatchLdnull(),
            ins => ins.MatchCallvirt<GraphicsDevice>(nameof(GraphicsDevice.SetRenderTarget)));
        cur.EmitDelegate(static () => GradientNameRenderer.Prepare());

        cur.GotoNext(ins => ins.MatchRet());
        cur.EmitDelegate(static () => Instance.miaoNetContext?.Render());
    }

    private static void Level_Begin(Action<Level> original, Level level)
    {
        original(level);
        PlayerLocationChanged?.Invoke(PlayerLocation.FetchFrom(level.Session), true);
    }

    private static void Level_LoadLevel(Action<Level, Player.IntroTypes, bool> original, Level level, Player.IntroTypes intro, bool fromLoader)
    {
        if (fromLoader)
        {
            level.Add(new GhostRenderLayerEntity(isHigh: false));
            level.Add(new GhostRenderLayerEntity(isHigh: true));
        }
        original(level, intro, fromLoader);
        if (!fromLoader)
            PlayerLocationChanged?.Invoke(PlayerLocation.FetchFrom(level.Session), false);
    }

    private static void Level_AfterUpdate(Action<Level> original, Level level)
    {
        original(level);
        Level_OnAfterUpdate(level);
    }

    private static void OnSceneTransition(Action<Engine, Scene, Scene> original, Engine engine, Scene from, Scene to)
    {
        original(engine, from, to);
        if (to is Editor.MapEditor editor)
            PlayerLocationChanged?.Invoke(new PlayerLocation(editor.mapData.Area, string.Empty), false);
    }

    private static void LevelExit_Begin(Action<LevelExit> original, LevelExit exit)
    {
        PlayerLocationChanged?.Invoke(PlayerLocation.Empty, true);
        original(exit);
    }

    private static void Overworld_Begin(Action<Overworld> original, Overworld self)
    {
        original(self);
        PlayerLocationChanged?.Invoke(PlayerLocation.Empty, true);
        if (Instance.miaoNetContext is not null)
            Instance.miaoNetContext.MainComponent.LastLocationBeforeTeleport = (null, null, 0);
        if (seenOverworld)
            return;
        seenOverworld = true;
        MiaoNetResources.LoadDialogAndAudio();
#if !DEBUG
        if (!Settings.ConnectOnGameStart)
            return;
#endif
        Instance.MiaoNetContext.Connect();
    }

    private static PlayerDeadBody? Player_Die(Func<Player, Vector2, bool, bool, PlayerDeadBody?> orig, Player self, Vector2 direction, bool evenIfInvincible, bool registerDeathInStats)
    {
        var body = orig(self, direction, evenIfInvincible, registerDeathInStats);
        if (body is not null)
        {
            PlayerDied?.Invoke(self, direction);
        }
        return body;
    }

    private static void ReloadOptions(Action<OuiOptions> original, OuiOptions options)
    {
        original(options);
        TextMenu parent = options.menu;
        parent.Add(new TextMenu.Button(Dialog.Get("miaonet_menu_options")).Pressed(() =>
        {
            parent.Focused = parent.Visible = false;
            TextMenu menu = new();
            MenuMiaoNetOptions.BuildHeader(menu);
            MenuMiaoNetOptions.BuildMenu(menu, false);
            menu.OnESC = menu.OnCancel = () =>
            {
                menu.Close();
                parent.Focused = parent.Visible = true;
                Instance.SaveSettings();
            };
            options.Scene.Add(menu);
        }));
    }

    private static void Level_Pause(ILContext il)
    {
        ILCursor cursor = new(il);
        cursor.GotoNext(instruction => instruction.MatchCallOrCallvirt<Scene>(nameof(Scene.Add)));
        cursor.EmitDup();
        cursor.EmitLdarg0();
        cursor.EmitLdarg2();
        cursor.EmitDelegate(Level_OnCreatePauseMenuButtons);
    }

    private static void Level_OnCreatePauseMenuButtons(TextMenu menu, Level level, bool minimal)
    {
        int menuOptionsIndex = menu.items.FindIndex(item =>
            item.GetType() == typeof(TextMenu.Button)
            && ((TextMenu.Button)item).Label == Dialog.Clean("menu_pause_options")
        );

        if (menuOptionsIndex == -1)
            return;

        TextMenu.Item item = new TextMenu.Button(Dialog.Get("miaonet_menu_options"));
        item.Pressed(() =>
        {
            menu.RemoveSelf();
            level.PauseMainMenuOpen = false;
            int returnIndex = menu.IndexOf(item);

            level.Paused = true;
            bool oldAllowHudHide = level.AllowHudHide;
            level.AllowHudHide = false;
            TextMenu options = new TextMenu();
            MenuMiaoNetOptions.BuildHeader(options);
            MenuMiaoNetOptions.BuildMenu(options, true);
            options.OnESC = options.OnCancel = () =>
            {
                Audio.Play(SFX.ui_main_button_back);
                level.AllowHudHide = oldAllowHudHide;
                level.Pause(returnIndex, minimal);
                options.Close();
                Instance.SaveSettings();
            };
            options.OnPause = () =>
            {
                Audio.Play(SFX.ui_main_button_back);
                level.AllowHudHide = oldAllowHudHide;
                level.Paused = false;
                options.Close();
                Instance.SaveSettings();
            };
            level.Add(options);
        });

        menu.Add(item);
        menu.items.RemoveAt(menu.items.Count - 1);
        menu.items.Insert(menuOptionsIndex + 1, item);
    }
}
