namespace Celeste.Mod.MiaoNet;

public static class MiaoNetResources
{
    public static void LoadDialogAndAudio()
    {
        LoadChineseGlyphs();
        MiaoNetSFX.LoadContent();
        var english = ReadDialog("English");
        var chinese = ReadDialog("Simplified Chinese");
        foreach (var language in Dialog.Languages.Values)
        {
            AddDialog(language, english);
            if (language.Id == "schinese")
                AddDialog(language, chinese);
        }
    }

    private static void LoadChineseGlyphs()
    {
        const string path = "Content/Fonts/chinese.fnt";
        using var stream = typeof(MiaoNetModule).Assembly.GetManifestResourceStream(path);
        if (stream is null)
            return;

        var xml = new System.Xml.XmlDocument();
        xml.Load(stream);
        var language = Dialog.Languages["schinese"];
        var font = Fonts.Load(language.FontFace);
        var extra = new PixelFont(font.Face).AddFontSize(path, xml.DocumentElement!, MiaoNetGraphics.FontPages);
        var target = font.Get(extra.Size);
        foreach (var (id, glyph) in extra.Characters)
            target.Characters.TryAdd(id, glyph);
    }

    internal static Stream Open(string name)
        => typeof(MiaoNetModule).Assembly.GetManifestResourceStream(name)
            ?? throw new FileNotFoundException("Missing embedded MiaoNet resource.", name);

    internal static byte[] ReadBytes(string name)
    {
        using var stream = Open(name);
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static Dictionary<string, string> ReadDialog(string name)
    {
        using var reader = new StreamReader(Open($"Content/Dialog/{name}.txt"));
        Dictionary<string, string> entries = new(StringComparer.OrdinalIgnoreCase);
        string key = "";
        while (reader.ReadLine() is string line)
        {
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;
            int separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator >= 0)
            {
                key = line[..separator].TrimEnd();
                entries[key] = line[(separator + 1)..].TrimStart();
            }
            else
            {
                string previous = entries[key];
                entries[key] = previous.Length == 0 ? line : previous + "{break}" + line;
            }
        }
        return entries;
    }

    private static void AddDialog(Language language, Dictionary<string, string> entries)
    {
        foreach (var (key, value) in entries)
        {
            string text = Language.insert.Replace(value, match => entries[match.Groups[1].Value]);
            language.Dialog[key] = text;
            string clean = text.Replace("{break}", "\n", StringComparison.Ordinal).Replace("{n}", "\n", StringComparison.Ordinal);
            language.Cleaned[key] = Language.command.Replace(clean, "");
        }
    }
}
