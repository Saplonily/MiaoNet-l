using System.Globalization;
using System.Reflection;
using Celeste.Mod.ChatInputBox;
using MiaoNet.Shared;
using Microsoft.Xna.Framework.Input;

namespace Celeste.Mod.MiaoNet;

public static class MenuMiaoNetOptions
{
    public static void BuildHeader(TextMenu menu)
    {
        TextMenu.Item item;
        item = new TextMenu.Header(Dialog.Get("miaonet_options_title"));
        menu.Add(item);
    }

    public static void BuildMenu(TextMenu menu, bool inGame)
    {
        MiaoNetModuleSettings settings = MiaoNetModule.Settings;

        TextMenu.Item item;

        string version = typeof(MiaoNetModule).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        item = new TextMenu.SubHeader($"MiaoNet | v{version}");
        menu.Add(item);

        // -- MiaoNet --

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_connected"),
            MiaoNetModule.Instance.MiaoNetContext.HasConnection
        ).Change(v =>
        {
            var context = MiaoNetModule.Instance.MiaoNetContext;
            if (v)
                context.Connect();
            else
                context.Disconnect();
        });
        menu.Add(item);

        #region Login State

        item = new TextMenu.SubHeader(Dialog.Get("miaonet_options_login_state"), false);
        menu.Add(item);

#if USE_CELEMIAO_AUTH
        item = new TextMenu.Button(Dialog.Get("miaonet_options_login"))
        {
            OnPressed = () =>
            {
                ClientRC.Start();

                string url = "https://bbs.celemiao.com/oauth/authorize?" +
                    "client_id=bN8BOz8IjLk981LFLckBq3XzA6fsDC0d" +
                    "&response_type=code" +
                    "&redirect_uri=http://localhost:21472/auth" +
                    "&scope=celeste.read";
                SDL3.SDL.SDL_OpenURL(url);
            }
        };
        menu.Add(item);
        item.AddDescription(menu, Dialog.Clean("miaonet_options_login_tip"));

        if (settings.LastName is not null)
        {
            string loggedInText = Dialog.Get("miaonet_options_last_logged_in_name") + settings.LastName;
            item = new TextMenu.Button(loggedInText);
            menu.Add(item);
        }
#else
        AddAuthPropButton(menu, inGame, Dialog.Get("miaonet_options_custom_auth_name"),
            () => settings.Name, v => settings.Name = v
        );
        AddAuthPropButton(menu, inGame, Dialog.Get("miaonet_options_custom_auth_prefix"),
            () => settings.Prefix, v => settings.Prefix = v
        );
        AddAuthPropButton(menu, inGame, Dialog.Get("miaonet_options_custom_auth_avatar_url"),
            () => settings.AvatarUrl, v => settings.AvatarUrl = v
        );

        static void AddAuthPropButton(TextMenu menu, bool inGame, string label, Func<string?> getter, Action<string> setter)
        {
            var button = new AuthButton(label, getter, setter, inGame);
            menu.Add(button);
            button.AddDescription(menu, Dialog.Get(inGame ? "miaonet_options_custom_auth_tip_in_game" : "miaonet_options_custom_auth_tip"));
        }
#endif

        #endregion

        #region Connection

        item = new TextMenu.SubHeader(Dialog.Get("miaonet_options_connection"), false);
        menu.Add(item);

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_connect_on_game_start"),
            settings.ConnectOnGameStart
        ).Change(v => settings.ConnectOnGameStart = v);
        menu.Add(item);

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_ignore_cert_revocation_status"),
            settings.IgnoreCertRevocationStatus
        ).Change(v => settings.IgnoreCertRevocationStatus = v);
        menu.Add(item);
        item.AddDescription(menu, Dialog.Clean("miaonet_options_ignore_cert_revocation_status_tip"));

        #endregion

        #region Visuals

        item = new TextMenu.SubHeader(Dialog.Get("miaonet_options_visuals"), false);
        menu.Add(item);

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_show_avatar"), settings.ShowAvatar
        ).Change(v => settings.ShowAvatar = v);
        menu.Add(item);
        item.AddDescription(menu, Dialog.Clean("miaonet_options_show_avatar_tip"));

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_show_own_name"), settings.ShowOwnName
        ).Change(v => settings.ShowOwnName = v);
        menu.Add(item);

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_player_light"), settings.PlayerLight
        ).Change(v => settings.PlayerLight = v);
        menu.Add(item);

        item = IntSlider(
            Dialog.Get("miaonet_options_player_opacity"), 0, 10, settings.PlayerOpacity
        ).Change(v => settings.PlayerOpacity = v);
        menu.Add(item);

        item = IntSlider(
            Dialog.Get("miaonet_options_self_name_opactiy"), 1, 10, settings.SelfNameOpacity
        ).Change(v => settings.SelfNameOpacity = v);
        menu.Add(item);

        item = IntSlider(
            Dialog.Get("miaonet_options_player_name_opacity"), 0, 10, settings.PlayerNameOpacity
        ).Change(v => settings.PlayerNameOpacity = v);
        menu.Add(item);

        item = IntSlider(
            Dialog.Get("miaonet_options_offscreen_player_name_opacity"), 0, 10, settings.OffScreenPlayerNameOpacity
        ).Change(v => settings.OffScreenPlayerNameOpacity = v);
        menu.Add(item);

        {
            TextMenu.Option<int> minPlayerOpacitySlider;
            minPlayerOpacitySlider = IntSlider(
                Dialog.Get("miaonet_options_min_player_opacity_multiplier"), 0, 9, settings.MinPlayerOpacityMultiplier
            ).Change(v => settings.MinPlayerOpacityMultiplier = v);
            minPlayerOpacitySlider.Visible = settings.DistanceBasedOpacity;

            item = new TextMenu.OnOff(
                Dialog.Get("miaonet_options_distance_based_opacity"), settings.DistanceBasedOpacity
            ).Change(v => settings.DistanceBasedOpacity = minPlayerOpacitySlider.Visible = v);
            menu.Add(item);
            menu.Add(minPlayerOpacitySlider);
        }

        item = IntSlider(
            Dialog.Get("miaonet_options_emote_opacity"), 0, 10, settings.EmoteOpacity
        ).Change(v => settings.EmoteOpacity = v);
        menu.Add(item);

        item = new EnumSlider<JumpthruType>(
            Dialog.Get("miaonet_options_group_photo_platform_type"),
            t => Dialog.Get($"miaonet_platform_type_{t}"), settings.GroupPhotoPlatformType
        ).Change(v => settings.GroupPhotoPlatformType = v);
        menu.Add(item);

        item = new SyncModeSlider(
            Dialog.Get("miaonet_options_followers_sync_mode"), settings.FollowersSyncMode
        ).Change(v => settings.FollowersSyncMode = v);
        menu.Add(item);
        item.AddDescription(menu, Dialog.Clean("miaonet_options_followers_sync_mode_tip"));

        item = new EnumSlider<ClipType>(
            Dialog.Get("miaonet_options_player_list_map_name_clip_type"),
            t => Dialog.Get($"miaonet_options_clip_type_{t}"), settings.PlayerListMapNameClipType
        ).Change(v => settings.PlayerListMapNameClipType = v);
        menu.Add(item);

        #endregion

        #region UI

        menu.Add(new TextMenu.SubHeader(Dialog.Get("miaonet_options_ui"), false));

        item = IntSlider(
            Dialog.Get("miaonet_options_player_list_ui_scale"), 1, 20, settings.PlayerListUIScale
        ).Change(v => settings.PlayerListUIScale = v);
        menu.Add(item);

        item = IntSlider(
            Dialog.Get("miaonet_options_chat_ui_scale"), 1, 20, settings.ChatUIScale
        ).Change(v => settings.ChatUIScale = v);
        menu.Add(item);

        item = IntSlider(
            Dialog.Get("miaonet_options_chat_message_padding"), 0, 8, settings.ChatMessagePadding
        ).Change(v => settings.ChatMessagePadding = v);
        menu.Add(item);

        item = IntSlider(
            Dialog.Get("miaonet_options_chat_background_opacity"), 0, 10, settings.ChatBackgroundOpacity
        ).Change(v => settings.ChatBackgroundOpacity = v);
        menu.Add(item);

        item = IntSlider(
            Dialog.Get("miaonet_options_chat_text_opacity"), 0, 10, settings.ChatTextOpacity
        ).Change(v => settings.ChatTextOpacity = v);
        menu.Add(item);

        item = IntSlider(
            Dialog.Get("miaonet_options_chat_display_duration"), 1, 12, settings.ChatDisplayDuration
        ).Change(v => settings.ChatDisplayDuration = v);
        menu.Add(item);

        item = IntSlider(
            Dialog.Get("miaonet_options_idle_chat_height"), 1, 10, settings.IdleChatHeight
        ).Change(v => settings.IdleChatHeight = v);
        menu.Add(item);

        item = IntSlider(
            Dialog.Get("miaonet_options_active_chat_height"), 1, 10, settings.ActiveChatHeight
        ).Change(v => settings.ActiveChatHeight = v);
        menu.Add(item);

        // folding details follow the master switch
        var foldWindow = IntSlider(
            Dialog.Get("miaonet_options_fold_window"), 1, 60, settings.FoldWindowSeconds
        ).Change(v => settings.FoldWindowSeconds = v);
        foldWindow.Disabled = !settings.MessageFolding;

        var foldCounter = new TextMenu.Option<bool>(Dialog.Get("miaonet_options_fold_counter"))
            .Change(v => settings.FancyFoldCounter = v);
        foldCounter.Add(Dialog.Get("miaonet_options_fold_counter_fancy"), true, settings.FancyFoldCounter);
        foldCounter.Add(Dialog.Get("miaonet_options_fold_counter_subtle"), false, !settings.FancyFoldCounter);
        foldCounter.Disabled = !settings.MessageFolding;

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_message_folding"), settings.MessageFolding
        ).Change(v =>
        {
            settings.MessageFolding = v;
            foldWindow.Disabled = !v;
            foldCounter.Disabled = !v;
        });

        menu.Add(item);
        menu.Add(foldWindow);
        menu.Add(foldCounter);

        #endregion

        #region Audio

        item = new TextMenu.SubHeader(Dialog.Get("miaonet_options_audio"), false);
        menu.Add(item);

        item = new SyncModeSlider(
            Dialog.Get("miaonet_options_player_audio_sync_mode"), settings.PlayerAudioSyncMode
        ).Change(v => settings.PlayerAudioSyncMode = v);
        menu.Add(item);
        item.AddDescription(menu, Dialog.Clean("miaonet_options_player_audio_sync_mode_tip"));

        item = IntSlider(
            Dialog.Get("miaonet_options_player_audio_volume"), 1, 10, settings.PlayerAudioVolume
        ).Change(v => settings.PlayerAudioVolume = v);
        menu.Add(item);

        #endregion

        #region Interactions

        item = new TextMenu.SubHeader(Dialog.Get("miaonet_options_interactions"), false);
        menu.Add(item);

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_player_interactions"), settings.PlayerInteractions
        ).Change(v => settings.PlayerInteractions = v);
        menu.Add(item);

        // if not using celemiao auth then this is meaningless
#if USE_CELEMIAO_AUTH || DEBUG
        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_live_mode"), settings.LiveMode
        ).Change(v => settings.LiveMode = v);
        menu.Add(item);
        item.AddDescription(menu, Dialog.Clean("miaonet_options_live_mode_tip"));
#endif

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_fireworks"), settings.Fireworks
        ).Change(v => settings.Fireworks = v);
        menu.Add(item);
        item.AddDescription(menu, Dialog.Clean("miaonet_options_fireworks_tip"));

        item = new TextMenu.Button(
            Dialog.Get("miaonet_options_open_emotes_file")
        ).Pressed(MiaoNetModule.Instance.OpenEmotesFile);
        menu.Add(item);
        item.AddDescription(menu, Dialog.Clean("miaonet_options_open_emotes_file_tip"));

        item = new TextMenu.Button(
            Dialog.Get("miaonet_options_reload_emote_settings")
        ).Pressed(MiaoNetModule.Instance.LoadEmotes);
        menu.Add(item);

        #endregion

        #region Behaviours

        item = new TextMenu.SubHeader(Dialog.Get("miaonet_options_behaviours"), false);
        menu.Add(item);

        item = new EnumSlider<ButtonMode>(
            Dialog.Get("miaonet_options_player_list_button_mode"),
            e => Dialog.Get($"miaonet_options_player_list_button_mode_{e}"),
            settings.PlayerListButtonMode
        ).Change(v => settings.PlayerListButtonMode = v);
        menu.Add(item);

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_enable_emote_wheel"),
            settings.EnableEmoteWheel
        ).Change(v => settings.EnableEmoteWheel = v);
        menu.Add(item);

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_teleport_temp_save"), settings.TeleportTempSave
        ).Change(v => settings.TeleportTempSave = v);
        menu.Add(item);
        item.AddDescription(menu, Dialog.Clean("miaonet_options_teleport_temp_save_tip"));

        item = new EnumSlider<TeleportBehaviour>(
            Dialog.Get("miaonet_options_teleport_behaviour"),
            e => Dialog.Get($"miaonet_options_teleport_behaviour_{e}"),
            settings.TeleportBehaviour
        ).Change(v => settings.TeleportBehaviour = v);
        menu.Add(item);

        item = new TextMenu.OnOff(
            Dialog.Get("miaonet_options_player_presence_message"),
            settings.PlayerPresenceMessages
        ).Change(v => settings.PlayerPresenceMessages = v);
        menu.Add(item);

        item = new EnumSlider<NewMessageShowingMode>(
            Dialog.Get("miaonet_options_new_messages_showing_mode"),
            value => Dialog.Get($"miaonet_options_new_messages_showing_mode_{value}"),
            settings.NewMessagesShowing
        ).Change(v => settings.NewMessagesShowing = v);
        menu.Add(item);
        item.AddDescription(menu, Dialog.Clean("miaonet_options_new_messages_showing_mode_tip"));

        #endregion

        AddKeyBindingsSection(menu, inGame);
    }

    public static void AddKeyBindingsSection(TextMenu menu, bool _)
    {
        menu.Add(new TextMenu.SubHeader(Dialog.Get("miaonet_options_key_bindings"), false));
        menu.Add(new TextMenu.Button(Dialog.Clean("options_keyconfig")).Pressed(() => OpenBindings(menu, false)));
        menu.Add(new TextMenu.Button(Dialog.Clean("options_btnconfig")).Pressed(() => OpenBindings(menu, true)));
    }

    private static TextMenu.Slider IntSlider(string label, int min, int max, int value)
        => new(label, i => i.ToString(CultureInfo.CurrentCulture), min, max, value);

    private static void AddDescription(this TextMenu.Item item, TextMenu menu, string text)
    {
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            menu.Add(new Description(item, line));
    }

    private sealed class Description : TextMenu.SubHeader
    {
        private readonly TextMenu.Item owner;
        private float progress;

        public Description(TextMenu.Item owner, string line) : base(line, false)
        {
            this.owner = owner;
            Visible = IncludeWidthInMeasurement = false;
        }

        public override void Update()
        {
            progress = Calc.Approach(progress, Container.Current == owner ? 1f : 0f, Engine.RawDeltaTime * 6f);
            Visible = progress > 0f;
        }

        public override float Height()
            => (base.Height() + Container.ItemSpacing) * Ease.CubeOut(progress) - Container.ItemSpacing;

        public override void Render(Vector2 position, bool highlighted)
        {
            float alpha = Container.Alpha * progress;
            ActiveFont.DrawOutline(Title, position, new Vector2(0f, 0.5f), Vector2.One * 0.6f,
                Color.Gray * alpha, 2f, Color.Black * (alpha * alpha * alpha));
        }
    }

    private sealed class AuthButton : TextMenu.Button
    {
        private InputBox? editor;

        public AuthButton(string label, Func<string?> getter, Action<string> setter, bool inGame)
            : base(Format(label, getter()))
        {
            if (inGame)
                return;

            OnPressed = () =>
            {
                Container.Focused = false;
                const float scale = 0.6f;
                editor = new InputBox(new ScalelessChatTextRenderer(scale, MiaoNetFont.ENZhsLineHeight * scale), null) { MaxTextLength = 36 };
                editor.SetText(getter() ?? string.Empty);
                editor.Activate();
                Container.OnUpdate += Edit;
                Container.OnClose += EndEdit;
            };

            void Edit()
            {
                if (editor!.IsComposing)
                    return;
                if (MInput.Keyboard.Pressed(Keys.Enter))
                {
                    setter(editor.Text.Trim());
                    Label = Format(label, getter());
                }
                else if (!MInput.Keyboard.Pressed(Keys.Escape))
                {
                    editor.Update();
                    return;
                }
                MInputHack.ConsumeAllInputs();
                EndEdit();
            }

            void EndEdit()
            {
                Container.OnUpdate -= Edit;
                Container.OnClose -= EndEdit;
                editor!.Deactivate();
                editor = null;
                Container.Focused = true;
            }
        }

        private static string Format(string label, string? value)
            => $"{label} {(value?.Length > 24 ? value[..24] + "..." : value)}";

        public override void Render(Vector2 position, bool highlighted)
        {
            base.Render(position, highlighted);
            editor?.Render();
        }
    }

    private sealed class SyncModeSlider : TextMenu.Option<SyncMode>
    {
        public SyncModeSlider(string label, SyncMode startValue) : base(label)
        {
            Add(Dialog.Get("miaonet_options_sync_mode_none"), SyncMode.None, startValue == SyncMode.None);
            Add(Dialog.Get("miaonet_options_sync_mode_receive"), SyncMode.Receive, startValue == SyncMode.Receive);
            Add(Dialog.Get("miaonet_options_sync_mode_send"), SyncMode.Send, startValue == SyncMode.Send);
            Add(Dialog.Get("miaonet_options_sync_mode_both"), SyncMode.Both, startValue == SyncMode.Both);
        }
    }

    private sealed class EnumSlider<T> : TextMenu.Option<T> where T : struct, Enum
    {
        public EnumSlider(string label, Func<T, string> enumLabelSelector, T startValue)
            : base(label)
        {
            foreach (T enumValue in Enum.GetValues(typeof(T)))
                Add(enumLabelSelector(enumValue), enumValue, enumValue.Equals(startValue));
        }
    }

    private static void OpenBindings(TextMenu menu, bool controller)
    {
        var settings = MiaoNetModule.Settings;
        TextMenu config = controller ? new ButtonConfigUI() : new KeyboardConfigUI();
        menu.Focused = false;
        config.OnClose = () =>
        {
            menu.Focused = true;
            MiaoNetModule.Instance.SaveSettings();
        };
        if (Engine.Scene is Level level)
        {
            bool allowHudHide = level.AllowHudHide;
            level.AllowHudHide = false;
            config.OnClose += () => level.AllowHudHide = allowHudHide;
        }

        if (settings.EmoteButtons.Count < settings.Emotes.Count)
        {
            while (settings.EmoteButtons.Count < settings.Emotes.Count)
                settings.EmoteButtons.Add(new());
            Input.Initialize();
        }

        // Keep vanilla's capture and cancel handling, but never let its reset touch game controls.
        config.Clear();
        config.Selection = -1;
        config.Add(new TextMenu.Header(Dialog.Clean(controller ? "BTN_CONFIG_TITLE" : "KEY_CONFIG_TITLE")));
        config.Add(new InputMappingInfo(controller));
        AddMap(Dialog.Get("miaonet_options_button_chat"), settings.ChatButton.Binding);
        AddMap(Dialog.Get("miaonet_options_button_chat_command"), settings.ChatCommandButton.Binding);
        AddMap(Dialog.Get("miaonet_options_button_player_list"), settings.PlayerListButton.Binding);
        AddMap(Dialog.Get("miaonet_options_button_create_fireworks"), settings.CreateFireworksButton.Binding);
        AddMap(Dialog.Get("miaonet_options_button_player_list_scroll_up"), settings.PlayerListScrollUp.Binding);
        AddMap(Dialog.Get("miaonet_options_button_player_list_scroll_down"), settings.PlayerListScrollDown.Binding);
        if (controller)
            AddMap(Dialog.Get("miaonet_options_button_emote_wheel_send_emote"), settings.EmoteWheelSendEmote.Binding);
        else
        {
            config.Add(new TextMenu.SubHeader(Dialog.Get("miaonet_options_button_emotes")));
            for (int i = 0; i < settings.Emotes.Count; i++)
                AddMap(PFormat.Format(CultureInfo.CurrentCulture, Dialog.Get("miaonet_options_button_emote_i"), i + 1), settings.EmoteButtons[i].Binding);
        }
        config.Add(new TextMenu.SubHeader(string.Empty));
        config.Add(new TextMenu.Button(Dialog.Clean("KEY_CONFIG_RESET"))
        {
            IncludeWidthInMeasurement = false,
            AlwaysCenter = true,
            OnPressed = () =>
            {
                var defaults = new MiaoNetModuleSettings { Emotes = settings.Emotes };
                defaults.ResetKeyBindings();
                while (defaults.EmoteButtons.Count < settings.EmoteButtons.Count)
                    defaults.EmoteButtons.Add(new());
                foreach (var (current, reset) in settings.GetButtonBindings().Zip(defaults.GetButtonBindings()))
                {
                    current.Keyboard = reset.Keyboard;
                    current.Controller = reset.Controller;
                }
                Input.Initialize();
            }
        });
        config.Position.Y = config.ScrollTargetY;
        Engine.Scene.Add(config);

        void AddMap(string label, Binding binding)
        {
            var setting = new TextMenu.Setting(label, binding, controller);
            if (config is KeyboardConfigUI keyboard)
            {
                setting.Pressed(() => { keyboard.remappingText = label; keyboard.Remap(binding); });
                setting.AltPressed(() => keyboard.Clear(binding));
            }
            else
            {
                var gamepad = (ButtonConfigUI)config;
                setting.Pressed(() => { gamepad.remappingText = label; gamepad.Remap(binding); });
                setting.AltPressed(() => gamepad.Clear(binding));
            }
            config.Add(setting);
        }
    }
}
