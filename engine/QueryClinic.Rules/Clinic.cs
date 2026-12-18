using System.Text.RegularExpressions;

namespace QueryClinic.Rules;

/// <summary>The three things the page asks for: a diagnosis, a check of a rewritten query, and a text without its values.</summary>
public static partial class Clinic
{
    public static IReadOnlyList<Rule> Rules { get; } =
    [
        new MissingWhere(), new DynamicSql(),
        new NotInNull(), new EqualsNull(), new OuterJoinFiltered(), new BetweenDates(), new LastIdentity(),
        new TextWithoutLength(), new TopWithoutOrder(), new DirtyRead(),
        new FunctionOnColumn(), new ScalarFunctionPerRow(), new RowByRow(), new OptionalParameter(),
        new LeadingWildcard(), new SelectStar(), new UnionDistinct(), new CountInsteadOfExists(),
        new CommaJoin(), new OrderByNumber(),
    ];

    public static Diagnosis Diagnose(string sql)
    {
        if (Script.Parse(sql, out var errors) is not { } script)
            return new Diagnosis([], errors, DialectHint(sql), 0, []);

        var findings = Rules
            .SelectMany(rule => rule.Check(script))
            .OrderBy(f => f.Severity).ThenBy(f => f.Start)
            .ToList();
        return new Diagnosis(findings, [], null, script.Tree.Batches.Sum(b => b.Statements.Count), Comparer.Tables(script));
    }

    public static Comparison Compare(string original, string rewritten) => Comparer.Compare(original, rewritten);

    public static string HideValues(string sql) => ValueMask.Apply(sql);

    /// <summary>Applies edits from the end of the text to the start, so that earlier positions stay valid.</summary>
    public static string Apply(string sql, IEnumerable<Edit> edits) =>
        edits.OrderByDescending(e => e.Start).Aggregate(sql, (text, e) => text.Remove(e.Start, e.Length).Insert(e.Start, e.Text));

    /// <summary>Names the likely reason when the text is SQL, but not the SQL of SQL Server.</summary>
    private static string? DialectHint(string sql)
    {
        if (sql.Contains('`')) return "Names in backticks are MySQL. SQL Server writes [name].";
        if (Limit().IsMatch(sql)) return "LIMIT is MySQL, PostgreSQL or SQLite. SQL Server uses TOP, or OFFSET ... FETCH.";
        if (DoubleColon().IsMatch(sql)) return "value::type is PostgreSQL. SQL Server uses CAST(value AS type).";
        if (Ilike().IsMatch(sql)) return "ILIKE is PostgreSQL. SQL Server uses LIKE, and the collation decides about upper and lower case.";
        if (FromDual().IsMatch(sql)) return "FROM dual is Oracle. SQL Server needs no FROM for a single row.";
        return null;
    }

    [GeneratedRegex(@"\bLIMIT\s+[\d@:?]", RegexOptions.IgnoreCase)] private static partial Regex Limit();
    [GeneratedRegex(@"[\w')]::\s*[a-z]", RegexOptions.IgnoreCase)] private static partial Regex DoubleColon();
    [GeneratedRegex(@"\bILIKE\b", RegexOptions.IgnoreCase)] private static partial Regex Ilike();
    [GeneratedRegex(@"\bFROM\s+dual\b", RegexOptions.IgnoreCase)] private static partial Regex FromDual();
}
