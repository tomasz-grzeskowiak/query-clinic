using System.Globalization;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace QueryClinic.Rules;

/// <summary>
/// Checks a rewritten query against the original without running either. It catches a model that invents a
/// column, loses a table or breaks the syntax. It cannot prove that both queries return the same rows.
/// </summary>
internal static class Comparer
{
    public static Comparison Compare(string original, string rewritten)
    {
        var before = Script.Parse(original, out _);
        var after = Script.Parse(rewritten, out var errors);
        if (before == null || after == null || after.Tree.Batches.Sum(b => b.Statements.Count) == 0)
        {
            var error = errors.Count > 0 ? $"Line {errors[0].Line}: {errors[0].Message}" : "There is no SQL to check.";
            return new Comparison(false, error, false, [], [], [], [], [], [], [], false, false, [], [], [], false);
        }

        var found = Clinic.Diagnose(original).Findings;
        var left = Clinic.Diagnose(rewritten).Findings;
        var foundRules = found.Select(f => f.Rule).Distinct().ToList();
        var leftRules = left.Select(f => f.Rule).Distinct().ToList();

        var (tablesBefore, tablesAfter) = (Tables(before), Tables(after));
        var (columnsBefore, columnsAfter) = (Columns(before), Columns(after));
        var hadStar = before.All<SelectStarExpression>().Any();

        var result = new Comparison(
            Parses: true,
            Error: null,
            SameKind: Kinds(before).SetEquals(Kinds(after)),
            MissingTables: Without(tablesBefore, tablesAfter),
            AddedTables: Without(tablesAfter, tablesBefore),
            MissingColumns: Without(columnsBefore, columnsAfter),
            AddedColumns: Without(columnsAfter, columnsBefore),
            LostFilters: Without(Filters(before), Filters(after)),
            LostValues: LostValues(before, after),
            MissingVariables: Without(Variables(before), Variables(after)),
            SameOutput: hadStar || SameOutput(before, after),
            SameOrder: SameOrder(before, after),
            Resolved: Without(foundRules, leftRules),
            Remaining: [.. foundRules.Intersect(leftRules)],
            Introduced: Without(leftRules, foundRules),
            Passed: false);

        return result with
        {
            Passed = result is
            {
                SameKind: true, SameOutput: true, SameOrder: true, Resolved.Count: > 0, Introduced.Count: 0,
                MissingTables.Count: 0, AddedTables.Count: 0, AddedColumns.Count: 0,
                LostFilters.Count: 0, LostValues.Count: 0, MissingVariables.Count: 0,
            },
        };
    }

    /// <summary>Tables the script reads or changes, without CTEs and temporary tables.</summary>
    public static IReadOnlyList<string> Tables(Script script)
    {
        var aliases = script.All<UpdateDeleteSpecificationBase>()
            .Where(u => u.FromClause.Sources().Any(t => t is TableReferenceWithAlias { Alias: not null } && t.Name().Is(TargetName(u))))
            .Select(u => (TSqlFragment)u.Target)
            .ToHashSet<TSqlFragment>(ReferenceEqualityComparer.Instance);

        return Distinct(script.All<NamedTableReference>()
            .Where(t => !aliases.Contains(t) && !t.IsTemporary() && !script.CteNames.Contains(t.SchemaObject.BaseIdentifier.Value))
            .Select(t => Name(t.SchemaObject)));
    }

    private static string? TargetName(UpdateDeleteSpecificationBase change) =>
        (change.Target as NamedTableReference)?.SchemaObject.BaseIdentifier.Value;

    /// <summary>dbo is the default schema, so dbo.Orders and Orders count as the same table.</summary>
    private static string Name(SchemaObjectName name) => string.Join('.', name.Identifiers
        .Select(i => i.Value)
        .Where((part, i) => i == name.Identifiers.Count - 1 || part.Length > 0 && !(i == name.Identifiers.Count - 2 && part.Is("dbo"))));

    private static IReadOnlyList<string> Columns(Script script)
    {
        // Names the query makes up itself, such as aliases, are not columns of a table.
        var own = script.All<SelectScalarExpression>().Select(e => e.ColumnName?.Value)
            .Concat(script.All<CommonTableExpression>().SelectMany(c => c.Columns).Select(c => c.Value))
            .Concat(script.All<TableReferenceWithAliasAndColumns>().SelectMany(t => t.Columns).Select(c => c.Value))
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Distinct(script.Columns(script.Tree, nestedQueries: true).Select(c => c.Column()).Where(c => !own.Contains(c)));
    }

    /// <summary>Columns that decide which rows are returned: in WHERE, ON and HAVING.</summary>
    private static List<string> Filters(Script script) => Distinct(
        script.All<WhereClause>().Select(w => (TSqlFragment?)w.SearchCondition)
            .Concat(script.All<QualifiedJoin>().Select(j => j.SearchCondition))
            .Concat(script.All<HavingClause>().Select(h => h.SearchCondition))
            .OfType<TSqlFragment>()
            .SelectMany(c => script.Columns(c, nestedQueries: true))
            .Select(c => c.Column()));

    /// <summary>
    /// Text and longer numbers that the new query no longer mentions. A year that moved into a date range
    /// is still there as part of '20250101', so it does not count as lost.
    /// </summary>
    private static List<string> LostValues(Script before, Script after)
    {
        var left = string.Join('\n', after.All<Literal>().Select(l => l.Value)).Replace("-", "");
        return Distinct(before.All<Literal>()
            .Where(l => l is StringLiteral { Value.Length: > 0 } or IntegerLiteral { Value.Length: > 2 } or NumericLiteral or MoneyLiteral)
            .Select(l => l.Value)
            .Where(v => !left.Contains(v.Replace("-", ""), StringComparison.OrdinalIgnoreCase) && !DayAfterIsIn(left, v)));

        // BETWEEN ... AND '20250131' correctly becomes < '20250201'.
        static bool DayAfterIsIn(string text, string value) =>
            value.Length >= 8 && DateTime.TryParseExact(value.Replace("-", "")[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            && text.Contains(day.AddDays(1).ToString("yyyyMMdd", CultureInfo.InvariantCulture));
    }

    /// <summary>Compares the sort columns of the last SELECT. A query that had no order may get one.</summary>
    private static bool SameOrder(Script before, Script after) =>
        Order(before) is not { Count: > 0 } wanted || Order(after) is { } found && wanted.SequenceEqual(found, StringComparer.OrdinalIgnoreCase);

    private static List<string> Order(Script script)
    {
        var query = script.All<SelectStatement>().LastOrDefault()?.QueryExpression;
        return [.. query?.OrderByClause?.OrderByElements.Select(e =>
        {
            var name = e.Expression switch
            {
                IntegerLiteral number when int.TryParse(number.Value, out var i) && Output(script)?.ElementAtOrDefault(i - 1) is { } column => column,
                ColumnReferenceExpression { MultiPartIdentifier: not null } column => column.Column(),
                var other => script.Text(other),
            };
            return e.SortOrder == SortOrder.Descending ? name + " desc" : name;
        }) ?? []];
    }

    private static IReadOnlyList<string> Variables(Script script)
    {
        var declared = script.All<DeclareVariableElement>().Select(d => d.VariableName.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Distinct(script.All<VariableReference>().Select(v => v.Name).Where(v => !declared.Contains(v)));
    }

    private static HashSet<string> Kinds(Script script) =>
        [.. script.All<TSqlStatement>().Select(s => s.GetType().Name).Where(n => n is
            nameof(SelectStatement) or nameof(InsertStatement) or nameof(UpdateStatement) or nameof(DeleteStatement) or nameof(MergeStatement))];

    /// <summary>Compares the column list of the last SELECT: the number of columns, and the names where both have one.</summary>
    private static bool SameOutput(Script before, Script after)
    {
        var (left, right) = (Output(before), Output(after));
        if (left == null || right == null) return left == right;
        return left.Count == right.Count && left.Zip(right).All(p => p.First == null || p.Second == null || p.First.Is(p.Second));
    }

    private static List<string?>? Output(Script script)
    {
        var query = script.All<SelectStatement>().LastOrDefault()?.QueryExpression;
        while (query is BinaryQueryExpression union) query = union.FirstQueryExpression;
        return query.Simple()?.SelectElements.Select(e => e switch
        {
            SelectScalarExpression { ColumnName: { } alias } => alias.Value,
            SelectScalarExpression { Expression: ColumnReferenceExpression column } => column.Column(),
            _ => null,
        }).ToList();
    }

    private static List<string> Distinct(IEnumerable<string> names) => [.. names.Distinct(StringComparer.OrdinalIgnoreCase)];

    private static List<string> Without(IEnumerable<string> names, IEnumerable<string> other) =>
        [.. names.Except(other, StringComparer.OrdinalIgnoreCase)];
}
