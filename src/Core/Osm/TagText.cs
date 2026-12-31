using System.Text;
using Tags = System.Collections.Generic.Dictionary<string, string>;

namespace AtlasForge.Core;

/// <summary>One tag per line. The first unescaped equals sign separates key and value.</summary>
public static class TagText
{
    /// <summary>Write one escaped pair per line, sorted by key.</summary>
    public static string Format(IReadOnlyDictionary<string, string> tags) =>
        string.Join(
            Environment.NewLine,
            tags.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => Escape(p.Key).Replace("=", "\\=") + "=" + Escape(p.Value))
        );

    /// <summary>Escape backslashes and line breaks.</summary>
    public static string Escape(string value) =>
        value.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n");

    static string Read(string line, ref int index, bool key)
    {
        var result = new StringBuilder();
        while (index < line.Length)
        {
            char c = line[index++];
            if (key && c == '=')
                break;
            if (c == '\\' && index < line.Length)
            {
                char next = line[index];
                if (next is '\\' or 'n' or 'r' || key && next == '=')
                {
                    index++;
                    c = next switch
                    {
                        'n' => '\n',
                        'r' => '\r',
                        _ => next,
                    };
                }
            }
            result.Append(c);
        }
        return result.ToString();
    }

    /// <summary>Trim keys but preserve whitespace in values. Reject duplicate keys.</summary>
    /// <param name="text">One key=value pair per line. Blank lines are ignored.</param>
    /// <param name="tags">Parsed pairs. Only use this dictionary when the method returns null.</param>
    /// <returns>Null on success or a message identifying the first invalid line.</returns>
    public static string? Parse(string text, out Tags tags)
    {
        tags = new();
        using var reader = new StringReader(text);
        int number = 0;
        while (reader.ReadLine() is { } line)
        {
            number++;
            if (string.IsNullOrWhiteSpace(line))
                continue;
            int index = 0;
            var key = Read(line, ref index, true).Trim();
            var value = Read(line, ref index, false);
            if (key.Length == 0 || string.IsNullOrWhiteSpace(value))
                return $"Line {number} needs a key and value separated by =.";
            if (key.Length > Osm.MaxTagLength || value.Length > Osm.MaxTagLength)
                return $"Line {number} exceeds {Osm.MaxTagLength} characters in a key or value.";
            if (!tags.TryAdd(key, value))
                return $"Line {number} repeats the key “{key}”.";
        }
        return null;
    }
}
