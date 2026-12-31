namespace Celeste.Mod.MiaoNet;

public static class MiaoNetSFX
{
    // these sounds in original game don't have 3d effect
    // so we copied them and added the 3d effect
    // any better ways?
    public const string PlayerPreDeath = "event:/MiaoNet/player/predeath";
    public const string PlayerDeath = "event:/MiaoNet/player/death";
    public const string PlayerDeathGolden = "event:/MiaoNet/player/death_golden";
    public const string PlayerRevive = "event:/MiaoNet/player/revive";

    public const string ChatMention = SFX.ui_game_chatoptions_appear;

    internal static void LoadContent()
    {
        var system = Audio.GetSystem();
        byte[] bytes = MiaoNetResources.ReadBytes("Content/Audio/MiaoNet.bank");
        Audio.CheckFmod(system.loadBankMemory(bytes, FMOD.Studio.LOAD_BANK_FLAGS.NORMAL, out var bank));
        Audio.CheckFmod(bank.loadSampleData());

        // The custom bank has no strings bank, so register its events by GUID.
        using var reader = new StreamReader(MiaoNetResources.Open("Content/Audio/MiaoNet.guids.txt"));
        while (reader.ReadLine() is string line)
        {
            string[] pair = line.Split(' ', 2);
            if (pair.Length != 2 || !pair[1].StartsWith("event:/", StringComparison.Ordinal))
                continue;
            Audio.CheckFmod(FMOD.Studio.Util.parseID(pair[0], out var id));
            Audio.CheckFmod(system.getEventByID(id, out var description));
            Audio.cachedEventDescriptions[pair[1]] = description;
        }
    }
}
