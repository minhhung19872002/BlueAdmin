using System.Globalization;
using System.Text;

namespace BlueAdmin.IntegrationTests.Fakes;

/// <summary>
/// Test-only parser of the filter language of BlueID contract 8.2 (1.3): <c>attr op value</c>, <c>and</c>/<c>or</c>/<c>not</c>,
/// parentheses, ops eq ne sw co gt ge lt le in, strings in double quotes, case-insensitive text comparison, <c>null</c> with eq/ne.
/// </summary>
internal sealed class FakeFilter
{
    private readonly List<string> _tokens;
    private int _pos;
    private readonly Func<string, Func<FakeUser, string?>?> _attr;

    private FakeFilter(List<string> tokens, Func<string, Func<FakeUser, string?>?> attr)
    {
        _tokens = tokens;
        _attr = attr;
    }

    /// <summary>Null when the filter is invalid (400 filter_invalid).</summary>
    public static Func<FakeUser, bool>? Parse(string? text, Func<string, Func<FakeUser, string?>?> attr)
    {
        if (string.IsNullOrWhiteSpace(text)) return _ => true;
        try
        {
            var p = new FakeFilter(Tokenize(text), attr);
            var expr = p.Or();
            return p._pos == p._tokens.Count ? expr : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static List<string> Tokenize(string s)
    {
        var list = new List<string>();
        for (var i = 0; i < s.Length;)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c is '(' or ')' or ',' or '[' or ']') { list.Add(c.ToString()); i++; continue; }
            if (c == '"')
            {
                var sb = new StringBuilder("\"");
                i++;
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length) i++;
                    sb.Append(s[i++]);
                }
                if (i >= s.Length) throw new FormatException("unterminated string");
                i++;
                list.Add(sb.ToString());
                continue;
            }
            var start = i;
            while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('(' or ')' or ',' or '[' or ']')) i++;
            list.Add(s[start..i]);
        }
        return list;
    }

    private string Peek() => _pos < _tokens.Count ? _tokens[_pos] : "";

    private string Next() => _pos < _tokens.Count ? _tokens[_pos++] : throw new FormatException("unexpected end");

    private bool Is(string word) => string.Equals(Peek(), word, StringComparison.OrdinalIgnoreCase);

    private Func<FakeUser, bool> Or()
    {
        var left = And();
        while (Is("or"))
        {
            _pos++;
            var l = left;
            var r = And();
            left = u => l(u) || r(u);
        }
        return left;
    }

    private Func<FakeUser, bool> And()
    {
        var left = Unary();
        while (Is("and"))
        {
            _pos++;
            var l = left;
            var r = Unary();
            left = u => l(u) && r(u);
        }
        return left;
    }

    private Func<FakeUser, bool> Unary()
    {
        if (Is("not"))
        {
            _pos++;
            var inner = Unary();
            return u => !inner(u);
        }
        if (Peek() == "(")
        {
            _pos++;
            var e = Or();
            if (Next() != ")") throw new FormatException(") expected");
            return e;
        }
        return Comparison();
    }

    private static string? Literal(string token) =>
        token.StartsWith('"') ? token[1..] : token is "true" or "false" ? token : token == "null" ? null : decimal.TryParse(token, NumberStyles.Number, CultureInfo.InvariantCulture, out _) ? token : throw new FormatException("bad literal");

    private Func<FakeUser, bool> Comparison()
    {
        var get = _attr(Next()) ?? throw new FormatException("unknown attribute");
        var op = Next().ToLowerInvariant();
        if (op == "in")
        {
            if (Next() is not ("(" or "[")) throw new FormatException("( expected");
            var values = new List<string?>();
            while (true)
            {
                values.Add(Literal(Next()));
                var sep = Next();
                if (sep is ")" or "]") break;
                if (sep != ",") throw new FormatException(", expected");
            }
            return u => values.Any(v => string.Equals(get(u), v, StringComparison.OrdinalIgnoreCase));
        }
        var value = Literal(Next());
        return op switch
        {
            "eq" => u => string.Equals(get(u) ?? null, value, StringComparison.OrdinalIgnoreCase),
            "ne" => u => !string.Equals(get(u), value, StringComparison.OrdinalIgnoreCase),
            "sw" when value is not null => u => get(u)?.StartsWith(value, StringComparison.OrdinalIgnoreCase) == true,
            "co" when value is not null => u => get(u)?.Contains(value, StringComparison.OrdinalIgnoreCase) == true,
            "gt" when value is not null => u => string.Compare(get(u), value, StringComparison.OrdinalIgnoreCase) > 0,
            "ge" when value is not null => u => string.Compare(get(u), value, StringComparison.OrdinalIgnoreCase) >= 0,
            "lt" when value is not null => u => get(u) is { } v && string.Compare(v, value, StringComparison.OrdinalIgnoreCase) < 0,
            "le" when value is not null => u => get(u) is { } v && string.Compare(v, value, StringComparison.OrdinalIgnoreCase) <= 0,
            _ => throw new FormatException("bad operator"),
        };
    }
}
