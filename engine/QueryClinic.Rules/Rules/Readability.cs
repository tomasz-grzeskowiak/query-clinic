using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace QueryClinic.Rules;

public sealed class CommaJoin : Rule
{
    public override RuleInfo Info { get; } = new(
        "comma-join",
        "Tables joined with a comma",
        Severity.Medium, Group.Readability,
        "The old style hides the join condition among the filters. Forget it once and every row of one table is combined with every row of the other.",
        "Write INNER JOIN ... ON, so that a missing join condition is a syntax error instead of a slow query with wrong rows.",
        Learn + "t-sql/queries/from-transact-sql",
        "SELECT c.Name, o.OrderId\nFROM dbo.Customers AS c, dbo.Orders AS o\nWHERE c.CustomerId = o.CustomerId;",
        "SELECT c.Name, o.OrderId\nFROM dbo.Customers AS c\nINNER JOIN dbo.Orders AS o ON c.CustomerId = o.CustomerId;");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var query in script.All<QuerySpecification>())
        {
            if (query.FromClause is not { TableReferences.Count: > 1 } from) continue;

            var tables = from.TableReferences.OfType<NamedTableReference>().ToList();
            if (tables.Count < 2) continue; // FROM dbo.T AS t, t.Doc.nodes(...) is not a plain join

            var plan = tables.Count == from.TableReferences.Count ? Plan(script, query, tables) : null;
            var unlinked = plan?.FirstOrDefault(step => step.On.Count == 0).Table;
            var message = unlinked == null
                ? $"{List(tables.Select(t => t.Name()!))} are joined with a comma."
                : $"No condition links {unlinked.Name()} to the tables before it, so each of its rows is combined with every row of theirs.";

            yield return script.Report(Info, from.TableReferences[0], from.TableReferences[^1], message,
                severity: unlinked == null ? null : Severity.High,
                fix: plan != null && unlinked == null ? Rewrite(script, query, tables[0], plan) : null);
        }
    }

    /// <summary>For each table after the first, the WHERE conditions that tie it to the tables before it.</summary>
    private static List<(NamedTableReference Table, List<BooleanExpression> On)>? Plan(
        Script script, QuerySpecification query, List<NamedTableReference> tables)
    {
        var names = tables.Select(t => t.Name()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var links = new List<(BooleanExpression Condition, HashSet<string> Tables)>();
        foreach (var condition in query.WhereClause?.SearchCondition.Conjuncts() ?? [])
        {
            var columns = script.Columns(condition, nestedQueries: true).ToList();
            if (columns.Any(c => c.Qualifier() == null)) return null; // cannot tell which table it belongs to
            links.Add((condition, columns.Select(c => c.Qualifier()!).Where(names.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase)));
        }

        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { tables[0].Name()! };
        var plan = new List<(NamedTableReference, List<BooleanExpression>)>();
        foreach (var table in tables.Skip(1))
        {
            var name = table.Name()!;
            known.Add(name);
            plan.Add((table, [.. links.Where(l => l.Tables.Count > 1 && l.Tables.Contains(name) && l.Tables.IsSubsetOf(known)).Select(l => l.Condition)]));
        }
        return plan;
    }

    private static Fix Rewrite(Script script, QuerySpecification query, NamedTableReference first,
        List<(NamedTableReference Table, List<BooleanExpression> On)> plan)
    {
        var indent = new string(' ', Math.Max(0, query.FromClause.StartColumn - 1));
        var joins = plan.Select(step => $"\n{indent}INNER JOIN {script.Text(step.Table)} ON {string.Join(" AND ", step.On.Select(c => Part(script, c)))}");
        var firstEnd = first.StartOffset + first.FragmentLength;
        var last = plan[^1].Table;
        var edits = new List<Edit> { new(firstEnd, last.StartOffset + last.FragmentLength - firstEnd, string.Concat(joins)) };

        var moved = plan.SelectMany(step => step.On).ToHashSet<BooleanExpression>(ReferenceEqualityComparer.Instance);
        var where = query.WhereClause;
        var kept = where.SearchCondition.Conjuncts().Where(c => !moved.Contains(c)).Select(c => Part(script, c)).ToList();
        if (kept.Count > 0)
        {
            edits.Add(new(where.SearchCondition.StartOffset, where.SearchCondition.FragmentLength, string.Join(" AND ", kept)));
        }
        else
        {
            var start = where.StartOffset;
            while (start > 0 && char.IsWhiteSpace(script.Sql[start - 1])) start--;
            edits.Add(new(start, where.StartOffset + where.FragmentLength - start, ""));
        }
        return new Fix("Write it as INNER JOIN", edits);
    }

    /// <summary>Taking the conditions apart drops outer parentheses, which an OR needs back.</summary>
    private static string Part(Script script, BooleanExpression condition) =>
        condition is BooleanBinaryExpression ? $"({script.Text(condition)})" : script.Text(condition);

    private static string List(IEnumerable<string> names)
    {
        var all = names.ToList();
        return string.Join(", ", all.Take(all.Count - 1)) + " and " + all[^1];
    }
}

public sealed class OrderByNumber : Rule
{
    public override RuleInfo Info { get; } = new(
        "order-by-number",
        "Sorted by column number",
        Severity.Low, Group.Readability,
        "ORDER BY 2 means the second column of the list, whatever that is. Add or move a column and the sort order silently changes.",
        "Name the column or its alias.",
        Learn + "t-sql/queries/select-order-by-clause-transact-sql",
        "SELECT Name, City\nFROM dbo.Customers\nORDER BY 2;",
        "SELECT Name, City\nFROM dbo.Customers\nORDER BY City;");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var query in script.All<QueryExpression>())
        {
            foreach (var element in query.OrderByClause?.OrderByElements ?? [])
            {
                if (element.Expression is not IntegerLiteral number) continue;
                var name = NameOf(script, query, number.Value);
                yield return script.Report(Info, number,
                    name == null ? $"Sorts by column number {number.Value}." : $"Sorts by column number {number.Value}, which is {name}.",
                    fix: name == null ? null : new Fix($"Use {name}", [new Edit(number.StartOffset, number.FragmentLength, name)]));
            }
        }
    }

    private static string? NameOf(Script script, QueryExpression query, string number)
    {
        var isUnion = query is BinaryQueryExpression;
        while (query is BinaryQueryExpression union) query = union.FirstQueryExpression;
        if (query.Simple() is not { } select || !int.TryParse(number, out var position)) return null;

        // A star in front of the position shifts it by an unknown number of columns.
        var elements = select.SelectElements.Take(position).ToList();
        if (position < 1 || elements.Count < position || elements.Any(e => e is not SelectScalarExpression)) return null;

        return (SelectScalarExpression)elements[^1] switch
        {
            { ColumnName.Identifier: { } alias } => alias.Quote(),
            { ColumnName: null, Expression: ColumnReferenceExpression column } =>
                isUnion ? column.MultiPartIdentifier.Identifiers[^1].Quote() : script.Text(column),
            _ => null,
        };
    }
}
