using System.Diagnostics.CodeAnalysis;
using MiaoNet.Shared;

namespace Celeste.Mod.MiaoNet;

public sealed partial class PlayerListComponent
{
    public class PlayerListEntry : IPlayerListEntry
    {
        private static readonly Color DefaultColor = Color.LightGray;

        public readonly OnlinePlayer Player;
        internal readonly PlayerName Name;
        public string DisplayName => Name.FullText;
        public string? MapName;
        public string? MapRoom;
        public bool IsLocallyKnownMap;
        public Color MapNameColor = DefaultColor;
        public Color MapSideColor = DefaultColor;
        public MTexture? AreaIconTexture;
        public string? AreaModeText;
        public string? PingText;

        PlayerLocation IPlayerListEntry.Location => Player.Location;

        bool IPlayerListEntry.IsLocallyKnownMap => IsLocallyKnownMap;

        PlayerInfo IPlayerListEntry.PlayerInfo => Player.Info;

        public PlayerListEntry(OnlinePlayer player, bool showAvatar, ClipType clipType)
        {
            Player = player;
            Name = player.GetPlayerName(showAvatar);
            Update(clipType);
        }

        public void Update(ClipType clipType)
        {
            PlayerLocation loc = Player.Location;
            if (loc.IsEmpty)
            {
                IsLocallyKnownMap = true;
                MapName = null;
                MapRoom = null;
                AreaIconTexture = null;
                AreaModeText = null;
                MapNameColor = MapSideColor = DefaultColor;
            }
            else
            {
                AreaModeText = loc.Map.AreaModeCharacter.ToString();

                var areaData = loc.FindArea();
                if (areaData is not null)
                {
                    IsLocallyKnownMap = true;
                    MapName = Dialog.Get(areaData.Name);
                    MapRoom = Clip(loc.Room, clipType);

                    AreaIconTexture = GFX.Gui.GetOrDefault(areaData.Icon, null);
                    MapNameColor = Color.Lerp(areaData.TitleBaseColor, DefaultColor, 0.5f);
                    MapSideColor = Color.Lerp(areaData.TitleAccentColor, DefaultColor, 0.8f);
                }
                else
                {
                    IsLocallyKnownMap = false;
                    MapName = Clip(loc.Map.Sid, clipType);
                    MapRoom = Clip(loc.Room, clipType);
                    AreaIconTexture = null;
                    MapNameColor = MapSideColor = DefaultColor;
                }
            }
            UpdatePing();
        }

        public void UpdatePing()
            => PingText = Player.LastPing == -1 ? null : $"{Player.LastPing}ms";

        private static string Clip(string str, ClipType clipType)
        {
            const int ClipLength = 24;
            if (str.Length > ClipLength)
            {
                return clipType switch
                {
                    ClipType.None => str,
                    ClipType.KeepPrefix => $"{str[..ClipLength]}...",
                    ClipType.KeepSuffix => $"...{str.Substring(str.Length - ClipLength)}",
                };
            }
            else
            {
                return str;
            }
        }
    }
}
