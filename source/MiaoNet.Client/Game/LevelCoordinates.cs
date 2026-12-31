namespace Celeste.Mod.MiaoNet;

internal static class LevelCoordinates
{
    public static Vector2 WorldToScreen(this Level level, Vector2 position)
    {
        var (scale, offset) = GetTransform(level);
        var screen = level.Camera.CameraToScreen(position) * scale + offset;
        if (SaveData.Instance.Assists.MirrorMode)
            screen.X = Engine.Width - screen.X;
        return screen;
    }

    public static Vector2 ScreenToWorld(this Level level, Vector2 position)
    {
        if (SaveData.Instance.Assists.MirrorMode)
            position.X = Engine.Width - position.X;
        var (scale, offset) = GetTransform(level);
        return level.Camera.ScreenToCamera((position - offset) / scale);
    }

    private static (float Scale, Vector2 Offset) GetTransform(Level level)
    {
        const float width = 320f;
        Vector2 center = new(160f, 90f);
        float ratio = Engine.Width / width;
        float padding = level.ScreenPadding / center.X;
        float zoom = level.Zoom * (1f - padding);
        Vector2 pivot = level.ZoomTarget == 1f ? Vector2.Zero : (level.ZoomFocusPoint * level.ZoomTarget - center) / (level.ZoomTarget - 1f);
        return (ratio * zoom, ratio * (pivot * (1f - zoom) + center * padding));
    }
}
