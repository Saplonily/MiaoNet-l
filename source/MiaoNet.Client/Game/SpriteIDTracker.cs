using System.Runtime.CompilerServices;

namespace Celeste.Mod.MiaoNet;

public static class SpriteIDTracker
{
    private readonly static ConditionalWeakTable<Sprite, string> table = new();

    public static void Load()
    {
        MiaoNetModule.HookMethod<SpriteBank>(nameof(SpriteBank.Create), SpriteBank_Create);
        MiaoNetModule.HookMethod<SpriteBank>(nameof(SpriteBank.CreateOn), SpriteBank_CreateOn);
    }

    private static Sprite SpriteBank_Create(Func<SpriteBank, string, Sprite> orig, SpriteBank self, string id)
    {
        Sprite sprite = orig(self, id);
        table.AddOrUpdate(sprite, id);
        return sprite;
    }

    private static Sprite SpriteBank_CreateOn(
        Func<SpriteBank, Sprite, string, Sprite> orig,
        SpriteBank self, Sprite sprite, string id
    )
    {
        Sprite spriteCreatedOn = orig(self, sprite, id);
        table.AddOrUpdate(spriteCreatedOn, id);
        return spriteCreatedOn;
    }

    public static string? LookupID(Sprite sprite)
    {
        if (table.TryGetValue(sprite, out string? value))
            return value;
        return null;
    }
}
