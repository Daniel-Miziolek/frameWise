using System.Text;
using System.Text.RegularExpressions;

namespace FrameWise.Games;

public enum ConfigFormat { Ini, Blk, Valve, Xml, Colon }

public sealed class ConfigDocument(ConfigFormat format, string text)
{
    public string Text { get; private set; } = text;

    public string? Get(string? section, string key)
    {
        var match = Find(section, key);
        return match is null ? null : match.Groups[2].Value.Trim();
    }

    public bool Set(string? section, string key, string value)
    {
        if (value.AsSpan().IndexOfAny("\r\n\"<>{}") >= 0) return false;
        var match = Find(section, key);
        if (match is null) return false;
        var group = match.Groups[2];
        Text = string.Concat(Text.AsSpan(0, group.Index), value, Text.AsSpan(group.Index + group.Length));
        return true;
    }

    private Match? Find(string? section, string key)
    {
        var name = Regex.Escape(key);
        if (format == ConfigFormat.Xml)
        {
            var element = new Regex($"(<{Regex.Escape(section ?? key)}\\b[^>]*?\\s{(section is null ? "value" : name)}=\")([^\"]*)(\")");
            var hit = element.Match(Text);
            return hit.Success ? hit : null;
        }
        var pattern = format switch
        {
            ConfigFormat.Ini => $"^([ \\t]*{name}[ \\t]*=[ \\t]*)([^\\r\\n]*)()",
            ConfigFormat.Blk => $"^([ \\t]*{name}:\\w+=\"?)([^\"\\r\\n]*)(\"?)",
            ConfigFormat.Valve => $"^([ \\t]*\"{name}\"[ \\t]+\")([^\"\\r\\n]*)(\")",
            _ => $"^({name}:)([^\\r\\n]*)()"
        };
        var regex = new Regex(pattern, RegexOptions.Multiline);
        var (start, end) = Range(section);
        if (start < 0) return null;
        var match = regex.Match(Text, start);
        return match.Success && match.Index < end ? match : null;
    }

    private (int Start, int End) Range(string? section)
    {
        if (section is null) return (0, Text.Length);
        var name = Regex.Escape(section);
        var (open, close) = format == ConfigFormat.Blk ? ($"^{name}\\{{", "^\\}") : ($"^\\[{name}\\]", "^\\[");
        var header = Regex.Match(Text, open, RegexOptions.Multiline);
        if (!header.Success) return (-1, -1);
        var start = Text.IndexOf('\n', header.Index);
        if (start < 0) return (-1, -1);
        var tail = new Regex(close, RegexOptions.Multiline).Match(Text, start + 1);
        return (start + 1, tail.Success ? tail.Index : Text.Length);
    }

    public static (string Text, Encoding Encoding) Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        Encoding encoding = bytes switch
        {
            [0xFF, 0xFE, ..] => Encoding.Unicode,
            [0xFE, 0xFF, ..] => Encoding.BigEndianUnicode,
            [0xEF, 0xBB, 0xBF, ..] => new UTF8Encoding(true),
            _ => new UTF8Encoding(false, true)
        };
        var skip = encoding.GetPreamble().Length;
        try { return (encoding.GetString(bytes, skip, bytes.Length - skip), encoding); }
        catch (DecoderFallbackException) { return (Encoding.Latin1.GetString(bytes), Encoding.Latin1); }
    }

    public static void Write(string path, string text, Encoding encoding)
    {
        var temp = path + ".framewise.tmp";
        File.WriteAllText(temp, text, encoding);
        File.Move(temp, path, true);
    }
}
