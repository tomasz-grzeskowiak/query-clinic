using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace QueryClinic.Rules;

/// <summary>
/// Replaces the data in a query before it is copied somewhere else: text, dates and long numbers get
/// placeholders and comments are removed. Table and column names stay, as the query makes no sense without them.
/// Works on tokens, so it also handles text with syntax errors.
/// </summary>
internal static partial class ValueMask
{
    public static string Apply(string sql)
    {
        var tokens = new TSql170Parser(initialQuotedIdentifiers: true).GetTokenStream(new StringReader(sql), out _);
        var dates = tokens.Where(t => IsText(t)).Select(t => Date().Match(Value(t).Text))
            .Where(m => m.Success).Select(m => m.Groups[1].Value.Replace("-", "")).Distinct().Order(StringComparer.Ordinal).ToList();
        var runsText = tokens.Any(t => t.Text.Is("sp_executesql")
            || t.TokenType is TSqlTokenType.Exec or TSqlTokenType.Execute && tokens.SkipWhile(n => !ReferenceEquals(n, t)).Skip(1)
                .First(n => n.TokenType != TSqlTokenType.WhiteSpace).TokenType == TSqlTokenType.LeftParenthesis);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        var numbers = new Dictionary<string, string>(StringComparer.Ordinal);

        var result = new StringBuilder(sql.Length);
        foreach (var token in tokens)
        {
            result.Append(token.TokenType switch
            {
                TSqlTokenType.SingleLineComment or TSqlTokenType.MultilineComment => "",
                TSqlTokenType.AsciiStringLiteral or TSqlTokenType.UnicodeStringLiteral => Text(token, texts, numbers, dates, runsText),
                TSqlTokenType.Integer or TSqlTokenType.Numeric or TSqlTokenType.Real or TSqlTokenType.Money => Number(token.Text, numbers),
                TSqlTokenType.HexLiteral => "0x00",
                _ => token.Text,
            });
        }
        return BlankLines().Replace(result.ToString(), "\n").Trim();
    }

    private static bool IsText(TSqlParserToken token) =>
        token.TokenType is TSqlTokenType.AsciiStringLiteral or TSqlTokenType.UnicodeStringLiteral;

    private static (string Prefix, string Text) Value(TSqlParserToken token)
    {
        var start = token.Text.IndexOf('\'');
        return (token.Text[..start], token.Text[(start + 1)..^1]);
    }

    private static string Text(TSqlParserToken token, Dictionary<string, string> texts, Dictionary<string, string> numbers,
        List<string> dates, bool runsText)
    {
        var (prefix, text) = Value(token);
        if (text.Length == 0 || !text.Any(char.IsLetterOrDigit) || JsonPath().IsMatch(text)) return token.Text;

        // Dates keep their order and format, so that ranges still make sense.
        if (Date().Match(text) is { Success: true } date)
        {
            var day = new DateTime(2001, 1, 1).AddDays(dates.IndexOf(date.Groups[1].Value.Replace("-", "")));
            return $"{prefix}'{day.ToString(text.Contains('-') ? "yyyy-MM-dd" : "yyyyMMdd", CultureInfo.InvariantCulture)}{date.Groups[2].Value}'";
        }

        // Inside dynamic SQL the command has to stay readable; only the values in it are replaced.
        if (runsText && SqlText().IsMatch(text))
        {
            var inner = QuotedValue().Replace(text, m => $"''{Placeholder(m.Groups[1].Value, texts)}''");
            inner = LongNumber().Replace(inner, m => Number(m.Value, numbers));
            return $"{prefix}'{inner}'";
        }

        var (open, close) = (text.StartsWith('%') ? "%" : "", text.Length > 1 && text.EndsWith('%') ? "%" : "");
        return $"{prefix}'{open}{Placeholder(text.Trim('%'), texts)}{close}'";
    }

    private static string Placeholder(string value, Dictionary<string, string> texts) =>
        texts.TryGetValue(value, out var known) ? known : texts[value] = $"text{texts.Count + 1}";

    /// <summary>Short numbers such as TOP 10 and years explain the query; longer ones may be keys or amounts.</summary>
    private static string Number(string number, Dictionary<string, string> numbers)
    {
        if (number.Count(char.IsDigit) < 4) return number;
        if (number.Length == 4 && int.TryParse(number, out var year) && year is >= 1900 and <= 2100) return number;
        return numbers.TryGetValue(number, out var known) ? known : numbers[number] = (1000 + numbers.Count + 1).ToString(CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2}|\d{8})([T ]\d{2}:\d{2}(?::\d{2}(?:\.\d+)?)?Z?)?$")] private static partial Regex Date();
    [GeneratedRegex(@"^\$(\.\w+|\[\d+\])*$")] private static partial Regex JsonPath();
    [GeneratedRegex(@"^\s*(SELECT|INSERT|UPDATE|DELETE|MERGE|WITH|EXEC|EXECUTE|FROM|WHERE|AND|OR|ORDER|GROUP|SET|DECLARE|JOIN)\b.*(=|@|\bFROM\b|\bBY\b|\bINTO\b)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SqlText();
    [GeneratedRegex(@"''([^']+)''")] private static partial Regex QuotedValue();
    [GeneratedRegex(@"(?<![\w@#.])\d{4,}(?:\.\d+)?(?!\w)")] private static partial Regex LongNumber();
    [GeneratedRegex(@"[ \t]*\n(\s*\n)+")] private static partial Regex BlankLines();
}
