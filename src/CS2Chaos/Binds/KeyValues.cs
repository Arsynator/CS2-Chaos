using System.Text;

namespace CS2Chaos.Binds;

public sealed record KvNode(string Key, string? Value, IReadOnlyList<KvNode> Children);

/// <summary>Minimal Valve KeyValues (vdf/vcfg) parser. Throws FormatException on malformed input.</summary>
public static class KeyValues
{
    private enum T { Str, Open, Close, End }

    public static KvNode Parse(string text)
    {
        int pos = 0;
        var children = ParseBlock(text, ref pos, topLevel: true);
        return new KvNode("", null, children);
    }

    private static List<KvNode> ParseBlock(string s, ref int pos, bool topLevel)
    {
        var list = new List<KvNode>();
        while (true)
        {
            var (t, key) = Next(s, ref pos);
            if (t == T.End)
            {
                if (topLevel) return list;
                throw new FormatException("Unexpected end of text: missing '}'.");
            }
            if (t == T.Close)
            {
                if (!topLevel) return list;
                throw new FormatException("Unexpected '}'.");
            }
            if (t == T.Open) throw new FormatException("Unexpected '{' where a key was expected.");

            var (t2, val) = Next(s, ref pos);
            if (t2 == T.Str) list.Add(new KvNode(key!, val, Array.Empty<KvNode>()));
            else if (t2 == T.Open) list.Add(new KvNode(key!, null, ParseBlock(s, ref pos, topLevel: false)));
            else throw new FormatException($"Key '{key}' has no value.");
        }
    }

    private static (T, string?) Next(string s, ref int p)
    {
        while (true)
        {
            while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
            if (p + 1 < s.Length && s[p] == '/' && s[p + 1] == '/')
            {
                while (p < s.Length && s[p] != '\n') p++;
                continue;
            }
            break;
        }
        if (p >= s.Length) return (T.End, null);
        char c = s[p];
        if (c == '{') { p++; return (T.Open, null); }
        if (c == '}') { p++; return (T.Close, null); }
        var sb = new StringBuilder();
        if (c == '"')
        {
            p++;
            while (true)
            {
                if (p >= s.Length) throw new FormatException("Unterminated quoted string.");
                char ch = s[p++];
                if (ch == '"') break;
                if (ch == '\\' && p < s.Length)
                {
                    char e = s[p++];
                    sb.Append(e switch { 'n' => '\n', 't' => '\t', _ => e });
                }
                else sb.Append(ch);
            }
        }
        else
        {
            while (p < s.Length && !char.IsWhiteSpace(s[p]) && s[p] != '{' && s[p] != '}' && s[p] != '"') sb.Append(s[p++]);
        }
        return (T.Str, sb.ToString());
    }
}
