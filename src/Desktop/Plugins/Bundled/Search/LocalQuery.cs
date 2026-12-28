using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AtlasForge;

/// <summary>Compile the local search expression once per submission.</summary>
internal sealed class LocalQuery(string text, bool sensitive, bool regex, IReadOnlySet<Key> selected)
{
    int pos;
    readonly StringComparison comparison = sensitive
        ? StringComparison.Ordinal
        : StringComparison.OrdinalIgnoreCase;

    internal Func<Feature, bool> Compile()
    {
        var test = Expression(0);
        if (More())
            throw Error("Unexpected token");
        return test;
    }

    FormatException Error(string message) => new($"{message} at character {pos + 1}.");

    bool More()
    {
        while (pos < text.Length && char.IsWhiteSpace(text[pos]))
            pos++;
        return pos < text.Length;
    }

    bool Take(string token)
    {
        if (!More() || !text.AsSpan(pos).StartsWith(token, StringComparison.Ordinal))
            return false;
        var end = pos + token.Length;
        if (char.IsLetter(token[0]) && end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '(')
            return false;
        pos = end;
        return true;
    }

    Func<Feature, bool> Expression(int depth)
    {
        List<Func<Feature, bool>> alternatives = [Conjunction(depth)];
        while (Take("||") || Take("|") || Take("OR"))
            alternatives.Add(Conjunction(depth));
        return alternatives.Count == 1 ? alternatives[0] : f => alternatives.Any(test => test(f));
    }

    Func<Feature, bool> Conjunction(int depth)
    {
        List<Func<Feature, bool>> terms = [Unary(depth)];
        while (More() && text[pos] is not (')' or '|') && !AtKeyword("OR"))
        {
            _ = Take("&&") || Take("&") || Take("AND");
            terms.Add(Unary(depth));
        }
        return terms.Count == 1 ? terms[0] : f => terms.All(test => test(f));
    }

    bool AtKeyword(string word)
    {
        var start = pos;
        var found = Take(word);
        pos = start;
        return found;
    }

    Func<Feature, bool> Unary(int depth)
    {
        if (depth > 48)
            throw Error("Too many nested expressions");
        if (Take("-") || Take("!") || Take("NOT"))
        {
            var excluded = Unary(depth + 1);
            return f => !excluded(f);
        }
        if (Take("("))
        {
            var group = Expression(depth + 1);
            if (!Take(")"))
                throw Error("Expected ')'");
            return group;
        }
        if (Take("OR") || Take("AND"))
            throw Error("Expected a search term");
        return Term();
    }

    string Word()
    {
        if (Take("\""))
        {
            var value = new StringBuilder();
            while (pos < text.Length)
            {
                var c = text[pos++];
                if (c == '"')
                    return value.ToString();
                if (c == '\\' && pos < text.Length && text[pos] is '"' or '\\')
                    c = text[pos++];
                value.Append(c);
            }
            throw Error("Missing closing quote");
        }
        var start = pos;
        while (pos < text.Length && !char.IsWhiteSpace(text[pos]) && !"()&|=!~<>\"".Contains(text[pos]))
            pos++;
        if (start == pos)
            throw Error("Expected a tag, value or expression");
        return text[start..pos];
    }

    Func<Feature, bool> Term()
    {
        var quoted = pos < text.Length && text[pos] == '"';
        var key = Word();
        foreach (var op in new[] { "!=", "!~", ">=", "<=", "=", "~", ">", "<" })
            if (Take(op))
                return Tag(key, op, Word());

        if (!quoted)
        {
            var colon = key.IndexOf(':');
            if (colon > 0)
            {
                var value = key[(colon + 1)..];
                return Filter(key[..colon], value.Length == 0 ? Word() : value);
            }
            switch (key.ToLowerInvariant())
            {
                case "selected":
                    return f => selected.Contains(f.Key);
                case "closed":
                    return f => f.Closed;
                case "area":
                    return Osm.IsArea;
                case "tagged":
                    return f => f.Tags.Count > 0;
                case "untagged":
                    return f => f.Tags.Count == 0;
                case "new":
                    return f => f.Key.Id < 0;
                case "modified":
                    return f => f.Action is "modify" or "create";
                case "*":
                    return _ => true;
            }
        }
        else if (Take(":"))
            return Tag(key, ":", Word());
        var contains = Match(key, true, regex);
        return f => f.Tags.Any(pair => contains(pair.Key) || contains(pair.Value));
    }

    Func<Feature, bool> Filter(string name, string value)
    {
        switch (name.ToLowerInvariant())
        {
            case "type":
                if (
                    !Enum.TryParse<Kind>(value, true, out var kind)
                    || !value.Equals(Enum.GetName(kind), StringComparison.OrdinalIgnoreCase)
                )
                    throw Error("Use type:node, type:way or type:relation");
                return f => f.Key.Type == kind;
            case "user":
                var user = Match(value, false, regex);
                return f => f.Revision?.User is { } u && user(u);
            case "role":
                var role = Match(value, false, regex);
                return f => f.Members.Any(m => role(m.Role));
            case "id":
                return Range(value, f => f.Key.Id);
            case "version":
                return Range(value, f => f.Version);
            case "changeset":
                return Range(value, f => f.Revision?.Changeset);
            case "tags":
                return Range(value, f => f.Tags.Count);
            case "nodes":
                return Range(value, f => f.Key.Type == Kind.Way ? f.Nodes.Length : null);
            case "members":
                return Range(value, f => f.Key.Type == Kind.Relation ? f.Members.Length : null);
            default:
                return Tag(name, ":", value);
        }
    }

    Func<Feature, bool> Range(string value, Func<Feature, long?> read)
    {
        var dash = value.Length == 0 ? -1 : value.IndexOf('-', 1);
        if (dash < 0 && long.TryParse(value, out var number))
            return f => read(f) == number;
        if (dash > 0 && long.TryParse(value[..dash], out var min))
        {
            if (dash == value.Length - 1)
                return f => read(f) >= min;
            if (long.TryParse(value[(dash + 1)..], out var max) && max >= min)
                return f => read(f) is { } n && n >= min && n <= max;
        }
        throw Error("Expected a number or range like 3-10");
    }

    Func<Feature, bool> Tag(string key, string op, string value)
    {
        var keyMatches = Match(key, false, regex);
        if (op == ":" && value == "-")
            return f => !f.Tags.Keys.Any(keyMatches);
        Func<string, bool> valueMatches;
        if (op is ">" or "<" or ">=" or "<=")
        {
            if (!Number(value, out var limit))
                throw Error("Expected a number");
            valueMatches = s =>
                Number(s, out var n)
                && op switch
                {
                    ">" => n > limit,
                    "<" => n < limit,
                    ">=" => n >= limit,
                    _ => n <= limit,
                };
        }
        else
            valueMatches = Match(value, op == ":", regex || op is "~" or "!~");
        var negate = op is "!=" or "!~";
        return f => negate != f.Tags.Any(pair => keyMatches(pair.Key) && valueMatches(pair.Value));
    }

    static bool Number(string s, out decimal n) =>
        decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n);

    Func<string, bool> Match(string pattern, bool partial, bool useRegex)
    {
        if (pattern == "*")
            return _ => true;
        if (!useRegex)
            return partial ? s => s.Contains(pattern, comparison) : s => s.Equals(pattern, comparison);
        var options =
            RegexOptions.CultureInvariant | (sensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
        var expression = new Regex(pattern, options, TimeSpan.FromMilliseconds(100));
        return expression.IsMatch;
    }
}
