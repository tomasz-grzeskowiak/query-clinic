using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace QueryClinic.Rules;

public sealed class NotInNull : Rule
{
    public override RuleInfo Info { get; } = new(
        "not-in-null",
        "NOT IN finds nothing if the list has a NULL",
        Severity.High, Group.WrongResult,
        "One NULL in the subquery makes every NOT IN comparison unknown, so the query returns no rows at all. No error, just an empty result.",
        "Use NOT EXISTS, which is not affected by NULL.",
        Learn + "t-sql/language-elements/in-transact-sql",
        "SELECT c.CustomerId\nFROM dbo.Customers AS c\nWHERE c.CustomerId NOT IN (SELECT o.CustomerId FROM dbo.Orders AS o);",
        "SELECT c.CustomerId\nFROM dbo.Customers AS c\nWHERE NOT EXISTS (\n    SELECT 1 FROM dbo.Orders AS o WHERE o.CustomerId = c.CustomerId\n);");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var predicate in script.All<InPredicate>())
        {
            if (!predicate.NotDefined || predicate.Subquery?.QueryExpression.Simple() is not { } query) continue;
            if (query.SelectElements is not [SelectScalarExpression { Expression: ColumnReferenceExpression column }]) continue;
            if (query.WhereClause?.SearchCondition.Conjuncts().Any(c => RulesOutNull(c, column)) == true) continue;

            var facts = script.Schema.FactsOf(column);
            if (facts is { Nullable: false }) continue;

            var name = script.Text(column);
            yield return script.Report(Info, predicate,
                facts == null
                    ? $"If a single {name} in the subquery is NULL, this condition is never true and the query returns nothing."
                    : $"{name} allows NULL. As soon as one is there, this condition is never true and the query returns nothing.",
                dependsOn: facts == null ? $"whether {name} can be NULL" : null,
                fix: Rewrite(script, predicate, query, column));
        }
    }

    private static bool RulesOutNull(BooleanExpression condition, ColumnReferenceExpression column) =>
        condition is BooleanIsNullExpression { IsNot: true } check
        && check.Expression.Bare() is ColumnReferenceExpression tested
        && tested.Column().Is(column.Column());

    private static Fix? Rewrite(Script script, InPredicate predicate, QuerySpecification query, ColumnReferenceExpression inner)
    {
        if (predicate.Expression.Bare() is not ColumnReferenceExpression outer) return null;
        if (query is not { GroupByClause: null, HavingClause: null, TopRowFilter: null, FromClause: { } from }) return null;

        // Both columns need a prefix, otherwise the inner column could end up compared with itself.
        if (Qualified(script, inner) is not { } left || Qualified(script, outer) is not { } right) return null;
        var outerName = outer.Qualifier() ?? script.Schema.SourceOf(outer)?.Name();
        if (from.Sources().Any(t => t.Name().Is(outerName))) return null;

        var where = $"{left} = {right}";
        if (query.WhereClause is { } existing)
        {
            var condition = script.Text(existing.SearchCondition);
            var isOr = existing.SearchCondition is BooleanBinaryExpression { BinaryExpressionType: BooleanBinaryExpressionType.Or };
            where = $"{(isOr ? $"({condition})" : condition)} AND {where}";
        }
        return new Fix("Use NOT EXISTS",
            [new Edit(predicate.StartOffset, predicate.FragmentLength, $"NOT EXISTS (SELECT 1 {script.Text(from)} WHERE {where})")],
            $"Rows where {script.Text(outer)} itself is NULL are returned after this change.");
    }

    private static string? Qualified(Script script, ColumnReferenceExpression column) =>
        column.Qualifier() != null ? script.Text(column)
        : script.Schema.SourceOf(column)?.Name() is { } table ? $"{table}.{script.Text(column)}"
        : null;
}

public sealed class EqualsNull : Rule
{
    public override RuleInfo Info { get; } = new(
        "equals-null",
        "Compared with NULL using = or <>",
        Severity.High, Group.WrongResult,
        "NULL means unknown, and a comparison with something unknown is never true. The condition matches no rows, even those where the column is NULL.",
        "Use IS NULL or IS NOT NULL.",
        Learn + "t-sql/language-elements/null-and-unknown-transact-sql",
        "SELECT OrderId\nFROM dbo.Orders\nWHERE ShippedDate = NULL;",
        "SELECT OrderId\nFROM dbo.Orders\nWHERE ShippedDate IS NULL;");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var comparison in script.All<BooleanComparisonExpression>())
        {
            var other = comparison.SecondExpression.Bare() is NullLiteral ? comparison.FirstExpression
                : comparison.FirstExpression.Bare() is NullLiteral ? comparison.SecondExpression
                : null;
            if (other == null) continue;

            var test = comparison.ComparisonType switch
            {
                BooleanComparisonType.Equals => "IS NULL",
                BooleanComparisonType.NotEqualToBrackets or BooleanComparisonType.NotEqualToExclamation => "IS NOT NULL",
                _ => null,
            };
            yield return script.Report(Info, comparison, $"{script.Text(comparison)} is never true.",
                fix: test == null ? null : new Fix($"Use {test}",
                    [new Edit(comparison.StartOffset, comparison.FragmentLength, $"{script.Text(other)} {test}")]));
        }
    }
}

public sealed class OuterJoinFiltered : Rule
{
    private static readonly HashSet<string> AcceptsNull = new(StringComparer.OrdinalIgnoreCase) { "ISNULL", "CONCAT", "CONCAT_WS", "CHOOSE" };

    public override RuleInfo Info { get; } = new(
        "outer-join-filtered",
        "WHERE cancels the outer join",
        Severity.High, Group.WrongResult,
        "A LEFT JOIN keeps rows without a match and fills the other side with NULL. A condition on that side in WHERE then removes exactly those rows.",
        "To keep the unmatched rows, move the condition into the ON clause. If you do not want them, write INNER JOIN.",
        Learn + "t-sql/queries/from-transact-sql",
        "SELECT c.Name, o.OrderId\nFROM dbo.Customers AS c\nLEFT JOIN dbo.Orders AS o ON o.CustomerId = c.CustomerId\nWHERE o.Status = 'Open';",
        "SELECT c.Name, o.OrderId\nFROM dbo.Customers AS c\nLEFT JOIN dbo.Orders AS o\n    ON o.CustomerId = c.CustomerId AND o.Status = 'Open';");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var query in script.All<QuerySpecification>())
        {
            if (query.FromClause == null || query.WhereClause?.SearchCondition == null) continue;
            var optional = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var table in query.FromClause.TableReferences) Collect(table, optional);
            if (optional.Count == 0) continue;

            foreach (var condition in query.WhereClause.SearchCondition.Conjuncts())
            {
                if (condition is not (BooleanComparisonExpression or LikePredicate or InPredicate or BooleanTernaryExpression)) continue;
                var column = script.Columns(condition).FirstOrDefault(c =>
                    c.Qualifier() is { } q && optional.ContainsKey(q) && !HandlesNull(script, c, condition));
                if (column == null) continue;

                yield return script.Report(Info, condition,
                    $"This condition drops the rows that the {optional[column.Qualifier()!]} kept without a match in {column.Qualifier()}.");
            }
        }
    }

    /// <summary>Finds the tables whose columns are NULL when there is no match, and the join that does it.</summary>
    private static void Collect(TableReference table, Dictionary<string, string> optional)
    {
        if (table is JoinParenthesisTableReference p) Collect(p.Join, optional);
        if (table is not JoinTableReference join) return;

        Collect(join.FirstTableReference, optional);
        Collect(join.SecondTableReference, optional);
        if (join is not QualifiedJoin qualified) return;

        var (sides, name) = qualified.QualifiedJoinType switch
        {
            QualifiedJoinType.LeftOuter => (join.SecondTableReference.Sources(), "LEFT JOIN"),
            QualifiedJoinType.RightOuter => (join.FirstTableReference.Sources(), "RIGHT JOIN"),
            QualifiedJoinType.FullOuter => (join.Sources(), "FULL JOIN"),
            _ => ([], ""),
        };
        foreach (var side in sides)
            if (side.Name() is { } alias) optional[alias] = name;
    }

    private static bool HandlesNull(Script script, TSqlFragment column, TSqlFragment condition) =>
        script.Ancestors(column).TakeWhile(a => !ReferenceEquals(a, condition)).Any(a =>
            a is CoalesceExpression or CaseExpression or IIfCall
            || a is FunctionCall call && AcceptsNull.Contains(call.FunctionName.Value));
}

public sealed class TopWithoutOrder : Rule
{
    public override RuleInfo Info { get; } = new(
        "top-without-order",
        "TOP without ORDER BY",
        Severity.Medium, Group.WrongResult,
        "Without ORDER BY, SQL Server may return any rows it likes. It often looks right until an index, a plan or the amount of data changes.",
        "Add ORDER BY with the column that decides which rows come first, plus a unique one to settle ties.",
        Learn + "t-sql/queries/top-transact-sql",
        "SELECT TOP (10) OrderId, Total\nFROM dbo.Orders;",
        "SELECT TOP (10) OrderId, Total\nFROM dbo.Orders\nORDER BY Total DESC, OrderId;");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var query in script.All<QuerySpecification>())
        {
            if (query.TopRowFilter is not { } top || query.OrderByClause != null || query.FromClause == null) continue;
            if (script.Parent(query) is ScalarSubquery subquery && script.Parent(subquery) is ExistsPredicate) continue;
            var rows = script.Text(top.Expression.Bare());
            if (rows == "0" || top.Percent && rows == "100") continue;

            yield return script.Report(Info, top, rows == "1" && !top.Percent
                ? "Which row this returns is left to chance."
                : $"Which {rows} {(top.Percent ? "percent of the " : "")}rows this returns is left to chance.");
        }
    }
}

public sealed partial class BetweenDates : Rule
{
    public override RuleInfo Info { get; } = new(
        "between-dates",
        "BETWEEN loses the last day",
        Severity.High, Group.WrongResult,
        "A date without a time means midnight. BETWEEN '20250101' AND '20250131' therefore ends when 31 January begins, and the rest of that day is missing.",
        "Use >= for the start and < for the day after the end. That works for every date type.",
        Learn + "t-sql/language-elements/between-transact-sql",
        "SELECT OrderId\nFROM dbo.Orders\nWHERE OrderDate BETWEEN '20250101' AND '20250131';",
        "SELECT OrderId\nFROM dbo.Orders\nWHERE OrderDate >= '20250101' AND OrderDate < '20250201';");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var between in script.All<BooleanTernaryExpression>())
        {
            if (between.TernaryExpressionType != BooleanTernaryExpressionType.Between) continue;
            if (between.FirstExpression.Bare() is not ColumnReferenceExpression column) continue;
            var type = script.Schema.FactsOf(column)?.Type;
            if (type is "date") continue;
            if (End(script, between.ThirdExpression.Bare()) is not { } end) continue;

            var name = script.Text(column);
            var text = $"{name} >= {script.Text(between.SecondExpression)} AND {name} < {end.Next}";
            if (script.Parent(between) is BooleanNotExpression) text = $"({text})";
            yield return script.Report(Info, between, end.Message,
                dependsOn: type == null ? $"whether {name} also stores a time" : null,
                fix: new Fix("Use >= and <", [new Edit(between.StartOffset, between.FragmentLength, text)]));
        }
    }

    private static (string Next, string Message)? End(Script script, ScalarExpression end)
    {
        if (end is VariableReference variable && script.Schema.TypeOf(variable.Name) is "date")
            return ($"DATEADD(DAY, 1, {variable.Name})",
                $"{variable.Name} is a date, so this stops at midnight when that day begins and the rest of it is left out.");
        if (end is not StringLiteral literal) return null;

        var lastSecond = LastSecond().Match(literal.Value);
        var text = lastSecond.Success ? lastSecond.Groups[1].Value : literal.Value;
        string[] formats = ["yyyy-MM-dd", "yyyyMMdd"];
        if (!DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return null;

        var next = day.AddDays(1).ToString(text.Contains('-') ? formats[0] : formats[1], CultureInfo.InvariantCulture);
        return ($"'{next}'", lastSecond.Success
            ? "Rows from the very end of the last day are left out; how many depends on how precisely the column stores time."
            : $"This stops at midnight when {day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)} begins, so the rest of that day is left out.");
    }

    [GeneratedRegex(@"^(\d{4}-?\d{2}-?\d{2})[T ]23:59(:59(\.\d+)?)?$")]
    private static partial Regex LastSecond();
}

public sealed class LastIdentity : Rule
{
    public override RuleInfo Info { get; } = new(
        "last-identity",
        "@@IDENTITY can return another table's key",
        Severity.High, Group.WrongResult,
        "@@IDENTITY is the last key created in the session, by anything. If the table has a trigger that inserts into a log table, you get the key of the log row.",
        "Use SCOPE_IDENTITY(), or the OUTPUT clause when you insert more than one row.",
        Learn + "t-sql/functions/scope-identity-transact-sql",
        "INSERT INTO dbo.Orders (CustomerId) VALUES (@customer);\nSELECT @@IDENTITY AS OrderId;",
        "INSERT INTO dbo.Orders (CustomerId) VALUES (@customer);\nSELECT SCOPE_IDENTITY() AS OrderId;");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var variable in script.All<GlobalVariableExpression>())
            if (variable.Name.Is("@@IDENTITY"))
                yield return script.Report(Info, variable, "A trigger on the table can change the value you get here.",
                    fix: new Fix("Use SCOPE_IDENTITY()", [new Edit(variable.StartOffset, variable.FragmentLength, "SCOPE_IDENTITY()")]));
    }
}

public sealed class DirtyRead : Rule
{
    public override RuleInfo Info { get; } = new(
        "dirty-read",
        "NOLOCK reads data that may not be real",
        Severity.Medium, Group.WrongResult,
        "NOLOCK reads changes that can still be rolled back. While data moves between pages it can also skip rows or return them twice, so totals can be wrong.",
        "Remove the hint. If queries then wait for each other, look at the database option READ_COMMITTED_SNAPSHOT, which solves that without wrong data.",
        Learn + "t-sql/queries/hints-transact-sql-table",
        "SELECT SUM(Total) AS Total\nFROM dbo.Orders WITH (NOLOCK);",
        "SELECT SUM(Total) AS Total\nFROM dbo.Orders;");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var hint in script.All<TableHint>())
            if (hint.HintKind is TableHintKind.NoLock or TableHintKind.ReadUncommitted)
                yield return script.Report(Info, hint,
                    script.Enclosing<NamedTableReference>(hint) is { } table
                        ? $"Rows from {script.Text(table.SchemaObject)} can be uncommitted, missing or doubled."
                        : "Rows can be uncommitted, missing or doubled.",
                    fix: new Fix("Remove the hint", [Without(script, hint)], "The query may then have to wait for changes that are still in progress."));

        foreach (var level in script.All<SetTransactionIsolationLevelStatement>())
            if (level.Level == IsolationLevel.ReadUncommitted)
                yield return script.Report(Info, level, "Every query after this line reads uncommitted data, as if each table had NOLOCK.");
    }

    /// <summary>Takes one hint out of WITH (...), or the whole list when nothing else is in it.</summary>
    private static Edit Without(Script script, TableHint hint)
    {
        var tokens = script.Tree.ScriptTokenStream;
        int Next(int i, int step)
        {
            do i += step; while (tokens[i].TokenType is TSqlTokenType.WhiteSpace or TSqlTokenType.SingleLineComment or TSqlTokenType.MultilineComment);
            return i;
        }

        var (from, to) = (hint.FirstTokenIndex, hint.LastTokenIndex);
        var (before, after) = (Next(from, -1), Next(to, 1));
        if (tokens[after].TokenType == TSqlTokenType.Comma)
        {
            to = Next(after, 1) - 1;
        }
        else if (tokens[before].TokenType == TSqlTokenType.Comma)
        {
            from = before;
        }
        else if (tokens[before].TokenType == TSqlTokenType.LeftParenthesis && tokens[after].TokenType == TSqlTokenType.RightParenthesis)
        {
            (from, to) = (before, after);
            if (tokens[Next(from, -1)].TokenType == TSqlTokenType.With) from = Next(from, -1);
            from = Next(from, -1) + 1; // and the space in front of it
        }
        var end = tokens[to].Offset + tokens[to].Text.Length;
        return new Edit(tokens[from].Offset, end - tokens[from].Offset, "");
    }
}

public sealed class TextWithoutLength : Rule
{
    private static readonly HashSet<string> TextTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "char", "varchar", "nchar", "nvarchar", "binary", "varbinary",
    };

    /// <summary>Functions whose result fits in 30 characters.</summary>
    private static readonly HashSet<string> ShortResults = new(StringComparer.OrdinalIgnoreCase)
    {
        "GETDATE", "SYSDATETIME", "GETUTCDATE", "SYSUTCDATETIME", "DATEADD", "DATEDIFF", "DATEPART", "YEAR", "MONTH", "DAY",
        "COUNT", "COUNT_BIG", "ROW_NUMBER", "ERROR_NUMBER", "ERROR_LINE", "SCOPE_IDENTITY", "LEN", "DATALENGTH", "ABS", "ROUND",
    };

    public override RuleInfo Info { get; } = new(
        "text-without-length",
        "Text type without a length",
        Severity.High, Group.WrongResult,
        "Without a length, varchar means 1 character in a declaration and 30 in CAST or CONVERT. Longer text is cut off, usually without an error.",
        "Always write the length, for example varchar(100).",
        Learn + "t-sql/data-types/char-and-varchar-transact-sql",
        "DECLARE @city varchar = 'Horsens';\nSELECT @city AS City;",
        "DECLARE @city varchar(50) = 'Horsens';\nSELECT @city AS City;");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var type in script.All<SqlDataTypeReference>())
        {
            var name = Schema.TypeName(type);
            if (type.Parameters.Count > 0 || !TextTypes.Contains(name)) continue;

            var unit = name.Contains("binary") ? "byte" : "character";
            var converted = script.Parent(type) switch
            {
                CastCall cast => cast.Parameter,
                ConvertCall convert => convert.Parameter,
                TryCastCall cast => cast.Parameter,
                TryConvertCall convert => convert.Parameter,
                _ => null,
            };
            if (converted == null)
                yield return script.Report(Info, type, $"{name} without a length holds 1 {unit} here.");
            else if (!FitsIn30(script, converted))
                yield return script.Report(Info, type, $"{name} without a length keeps only the first 30 {unit}s here.",
                    severity: Severity.Low, dependsOn: $"whether {script.Text(converted)} can be longer than that");
        }
    }

    private static bool FitsIn30(Script script, ScalarExpression value) => value.Bare() switch
    {
        VariableReference variable => script.Schema.IsNumberOrDate(variable.Name),
        ColumnReferenceExpression column => script.Schema.FactsOf(column) is { } facts && Schema.IsNumberOrDateType(facts.Type),
        StringLiteral literal => literal.Value.Length <= 30,
        Literal => true,
        FunctionCall { CallTarget: null } call => ShortResults.Contains(call.FunctionName.Value),
        _ => false,
    };
}
