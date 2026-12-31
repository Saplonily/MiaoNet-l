namespace Celeste.Mod.MiaoNet;

// will be updated even in freeze frames
[Tracked(inherited: true)]
public abstract class MiaoNetEntity : Entity
{
    protected MiaoNetEntity()
    {
    }

    protected MiaoNetEntity(Vector2 position) : base(position)
    {
    }
}
