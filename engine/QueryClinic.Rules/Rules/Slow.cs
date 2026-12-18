using System.Globalization;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace QueryClinic.Rules;

public sealed class FunctionOnColumn : Rule
{
    private static readonly HashSet<string> Aggregates = new(StringComparer.OrdinalIgnoreCase)
    {
        "SUM", "COUNT", "COUNT_BIG", "AVG", "MIN", "MAX", "STRING_AGG", "STDEV", "STDEVP", "VAR", "VARP",
    };

    public override RuleInfo Info { get; } = new(
        "function-on-column",
        "Calculation on a column in a filter",
        Severity.High, Group.Slow,
        "An index is sorted by the column, not by the result of a function on it. SQL Server has to work out the function for every row and reads the whole index or table.",
        "Leave the column alone and move the calculation to the other side of the comparison.",
        "https://learn.microsoft.com/en-us/troubleshoot/sql/database-engine/performance/troubleshoot-high-cpu-usage-issues",
        "SELECT OrderId\nFROM dbo.Orders\nWHERE YEAR(OrderDate) = 2025;",
        "SELECT OrderId\nFROM dbo.Orders\nWHERE OrderDate >= '20250101' AND OrderDate < '20260101';");

    public override IEnumerable<Finding> Check(Script script)
    {
        var conditions = script.All<WhereClause>().Select(w => w.SearchCondition)
            .Concat(script.All<QualifiedJoin>().Select(j => j.SearchCondition))
            .Where(c => c != null);

        foreach (var condition in conditions)
        {
            foreach (var predicate in script.BelowInSameQuery(condition).OfType<BooleanExpression>())
            {
                foreach (var (side, other) in Sides(predicate))
                {
                    if (other?.Bare() is ColumnReferenceExpression) continue; // that column can still be searched
                    if (Calculation(script, side.Bare()) is not { } column) continue;

                    var name = script.Text(column);
                    yield return script.Report(Info, side,
                        $"{Short(script.Text(side))} has to be worked out for every row, so an index on {name} cannot be searched.",
                        advice: Advice(side.Bare(), name),
                        dependsOn: $"whether {name} has an index and the table is large",
                        fix: Rewrite(script, predicate, side.Bare(), column));
                }
            }
        }
    }

    private static IEnumerable<(ScalarExpression Side, ScalarExpression? Other)> Sides(BooleanExpression predicate) => predicate switch
    {
        BooleanComparisonExpression c => [(c.FirstExpression, c.SecondExpression), (c.SecondExpression, c.FirstExpression)],
        LikePredicate like => [(like.FirstExpression, null)],
        InPredicate { Expression: { } tested } => [(tested, null)],
        BooleanTernaryExpression between => [(between.FirstExpression, null)],
        _ => [],
    };

    /// <summary>The column inside a calculation, or null when the expression does not stop an index search.</summary>
    private static ColumnReferenceExpression? Calculation(Script script, ScalarExpression expression)
    {
        switch (expression)
        {
            // SQL Server turns CAST(column AS date) into a range and can still search the index.
            case CastCall { DataType: var type, Parameter: var inner } when inner.Bare() is ColumnReferenceExpression && Schema.TypeName(type) == "date":
            case ConvertCall { DataType: var type2, Parameter: var inner2 } when inner2.Bare() is ColumnReferenceExpression && Schema.TypeName(type2) == "date":
                return null;
            case FunctionCall call when call.CallTarget != null || Aggregates.Contains(call.FunctionName.Value):
                return null;
            case FunctionCall or LeftFunctionCall or RightFunctionCall or CastCall or ConvertCall or TryCastCall or TryConvertCall
                or CoalesceExpression or NullIfExpression or BinaryExpression or UnaryExpression or CaseExpression or IIfCall or AtTimeZoneCall:
                return script.Columns(expression).FirstOrDefault();
            default:
                return null;
        }
    }

    private static string? Advice(ScalarExpression expression, string column) => expression switch
    {
        FunctionCall call => call.FunctionName.Value.ToUpperInvariant() switch
        {
            "YEAR" or "MONTH" or "DAY" or "DATEPART" or "DATENAME" or "DATETRUNC" or "FORMAT" or "EOMONTH" =>
                $"Compare {column} itself with the first day of the period and the first day after it.",
            "DATEDIFF" or "DATEDIFF_BIG" or "DATEADD" =>
                $"Calculate the limit once with DATEADD on the other side, so that {column} stands alone.",
            "UPPER" or "LOWER" =>
                $"Most databases use a case-insensitive collation, where 'a' already equals 'A' and the function is not needed. Otherwise set the collation on the column.",
            "RTRIM" => "Leave RTRIM out: SQL Server ignores trailing spaces when it compares text.",
            "LTRIM" or "TRIM" or "REPLACE" => "Clean the text when it is saved, or add an indexed computed column with the cleaned value.",
            "ISNULL" => $"Compare {column} directly. If rows with NULL should match too, add OR {column} IS NULL.",
            "SUBSTRING" => "If it starts at the first character, use LIKE 'abc%'. Otherwise add an indexed computed column.",
            _ => null,
        },
        LeftFunctionCall => $"Use {column} LIKE 'abc%', which can search the index.",
        CoalesceExpression => $"Compare {column} directly. If rows with NULL should match too, add OR {column} IS NULL.",
        CastCall or ConvertCall or TryCastCall or TryConvertCall => $"Convert the value on the other side to the type of {column} instead.",
        BinaryExpression => $"Move the calculation to the other side, so that {column} stands alone.",
        _ => null,
    };

    private static Fix? Rewrite(Script script, BooleanExpression predicate, ScalarExpression side, ColumnReferenceExpression column)
    {
        if (predicate is not BooleanComparisonExpression comparison || !ReferenceEquals(comparison.FirstExpression.Bare(), side)) return null;
        var name = script.Text(column);
        var value = comparison.SecondExpression.Bare();
        if (YearAndMonth(script, comparison, side, name) is { } month) return month;

        var (label, text, note) = side switch
        {
            FunctionCall { Parameters: [{ } part, { } start, { } end] } call when call.FunctionName.Value.Is("DATEDIFF")
                && script.Text(part).ToUpperInvariant() is "DAY" or "DD" or "D" && start.Bare() is ColumnReferenceExpression && !script.Columns(end).Any()
                && value is IntegerLiteral days && DaysAgo(name, script.Text(end), comparison.ComparisonType, int.Parse(days.Value, CultureInfo.InvariantCulture)) is { } since =>
                ("Compare with a fixed date", since, $"Same rows, as long as {name} is a date type."),

            ConvertCall { DataType: SqlDataTypeReference type, Style: IntegerLiteral style, Parameter: ColumnReferenceExpression }
                when comparison.ComparisonType == BooleanComparisonType.Equals && value is StringLiteral formatted
                && type.Parameters is [IntegerLiteral size] && Period(name, style.Value, size.Value, formatted.Value) is { } period =>
                ("Use a date range", period, $"Same rows, as long as {name} is a date type."),

            FunctionCall { Parameters: [ColumnReferenceExpression] } call when call.FunctionName.Value.Is("YEAR")
                && value is IntegerLiteral year && Year(name, comparison.ComparisonType, int.Parse(year.Value, CultureInfo.InvariantCulture)) is { } range =>
                ("Use a date range", range, $"Same rows, as long as {name} is a date type."),

            LeftFunctionCall { Parameters: [ColumnReferenceExpression, IntegerLiteral length] } when comparison.ComparisonType == BooleanComparisonType.Equals
                && value is StringLiteral start && start.Value.Length.ToString(CultureInfo.InvariantCulture) == length.Value
                && start.Value.IndexOfAny(['%', '_', '[']) < 0 && !start.Value.EndsWith(' ') =>
                ("Use LIKE", $"{name} LIKE {script.Text(start)[..^1]}%'", null),

            FunctionCall { Parameters: [ColumnReferenceExpression, Literal fallback] } call when call.FunctionName.Value.Is("ISNULL")
                && comparison.ComparisonType == BooleanComparisonType.Equals && value is Literal wanted && fallback.LiteralType == wanted.LiteralType =>
                fallback.Value == wanted.Value
                    ? ("Test for NULL separately", $"({name} = {script.Text(wanted)} OR {name} IS NULL)", null)
                    : ("Compare the column itself", $"{name} = {script.Text(wanted)}", null),

            _ => ((string?)null, "", (string?)null),
        };
        if (label == null) return null;

        if (script.Parent(predicate) is BooleanNotExpression && !text.StartsWith('(')) text = $"({text})";
        return new Fix(label, [new Edit(predicate.StartOffset, predicate.FragmentLength, text)], note);
    }

    /// <summary>YEAR(d) = 2025 AND MONTH(d) = 3 is one range, so both conditions are replaced together.</summary>
    private static Fix? YearAndMonth(Script script, BooleanComparisonExpression comparison, ScalarExpression side, string name)
    {
        if (DatePart(comparison) is not { } mine) return null;

        BooleanExpression top = comparison;
        while (script.Parent(top) is BooleanBinaryExpression { BinaryExpressionType: BooleanBinaryExpressionType.And } and) top = and;

        foreach (var other in Chain(top).OfType<BooleanComparisonExpression>())
        {
            if (DatePart(other) is not { } theirs || theirs.Part == mine.Part) continue;
            if (!script.Text(((FunctionCall)other.FirstExpression.Bare()).Parameters[0]).Is(name)) continue;

            var (year, month) = mine.Part == "YEAR" ? (mine.Number, theirs.Number) : (theirs.Number, mine.Number);
            if (year is < 1753 or > 9998 || month is < 1 or > 12) return null;
            var first = new DateTime(year, month, 1);
            var range = $"{name} >= '{first:yyyyMMdd}' AND {name} < '{first.AddMonths(1):yyyyMMdd}'";

            // Take the second condition out together with the AND that ties it to the chain.
            var parent = (BooleanBinaryExpression)script.Parent(other)!;
            var (from, to) = ReferenceEquals(parent.SecondExpression, other)
                ? (End(parent.FirstExpression), End(other))
                : (other.StartOffset, parent.SecondExpression.StartOffset);
            return new Fix("Use a date range",
                [new Edit(comparison.StartOffset, comparison.FragmentLength, range), new Edit(from, to - from, "")],
                $"Same rows, as long as {name} is a date type.");
        }
        return null;

        static int End(TSqlFragment f) => f.StartOffset + f.FragmentLength;

        static IEnumerable<BooleanExpression> Chain(BooleanExpression e) =>
            e is BooleanBinaryExpression { BinaryExpressionType: BooleanBinaryExpressionType.And } and
                ? Chain(and.FirstExpression).Concat(Chain(and.SecondExpression)) : [e];

        static (string Part, int Number)? DatePart(BooleanComparisonExpression c) =>
            c.ComparisonType == BooleanComparisonType.Equals
            && c.FirstExpression.Bare() is FunctionCall { Parameters: [ColumnReferenceExpression] } call
            && call.FunctionName.Value.ToUpperInvariant() is ("YEAR" or "MONTH") and var part
            && c.SecondExpression.Bare() is IntegerLiteral literal && int.TryParse(literal.Value, out var number)
                ? (part, number) : null;
    }

    /// <summary>DATEDIFF counts midnights, so "fewer than 30 days ago" starts at midnight 29 days ago.</summary>
    private static string? DaysAgo(string column, string now, BooleanComparisonType comparison, int days)
    {
        string Day(int ago) => $"DATEADD(DAY, {-ago}, CAST({now} AS date))";
        return comparison switch
        {
            BooleanComparisonType.LessThan => $"{column} >= {Day(days - 1)}",
            BooleanComparisonType.LessThanOrEqualTo => $"{column} >= {Day(days)}",
            BooleanComparisonType.GreaterThan => $"{column} < {Day(days)}",
            BooleanComparisonType.GreaterThanOrEqualTo => $"{column} < {Day(days - 1)}",
            BooleanComparisonType.Equals => $"{column} >= {Day(days)} AND {column} < {Day(days - 1)}",
            _ => null,
        };
    }

    /// <summary>CONVERT(varchar(7), d, 120) = '2025-03' compares a month that was first turned into text.</summary>
    private static string? Period(string column, string style, string size, string text)
    {
        var format = (style, size) switch
        {
            ("120" or "121" or "23" or "126" or "112", "4") => "yyyy",
            ("120" or "121" or "23" or "126", "7") => "yyyy-MM",
            ("120" or "121" or "23" or "126", "10") => "yyyy-MM-dd",
            ("112", "6") => "yyyyMM",
            ("112", "8") => "yyyyMMdd",
            _ => null,
        };
        if (format == null || !DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || from.Year is < 1753 or > 9998) return null;
        var to = format.Contains("dd") ? from.AddDays(1) : format.Contains("MM") ? from.AddMonths(1) : from.AddYears(1);
        return $"{column} >= '{from:yyyyMMdd}' AND {column} < '{to:yyyyMMdd}'";
    }

    private static string? Year(string column, BooleanComparisonType comparison, int year)
    {
        if (year is < 1753 or > 9998) return null;
        return comparison switch
        {
            BooleanComparisonType.Equals => $"{column} >= '{year}0101' AND {column} < '{year + 1}0101'",
            BooleanComparisonType.GreaterThanOrEqualTo => $"{column} >= '{year}0101'",
            BooleanComparisonType.GreaterThan => $"{column} >= '{year + 1}0101'",
            BooleanComparisonType.LessThan => $"{column} < '{year}0101'",
            BooleanComparisonType.LessThanOrEqualTo => $"{column} < '{year + 1}0101'",
            _ => null,
        };
    }

    private static string Short(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= 60 ? line : line[..57] + "...";
    }
}

public sealed class LeadingWildcard : Rule
{
    public override RuleInfo Info { get; } = new(
        "leading-wildcard",
        "LIKE pattern starts with %",
        Severity.Medium, Group.Slow,
        "An index works like a phone book: easy to search by the first letters, useless when you only know the middle. Every row has to be read.",
        "Drop the first % if you know how the text begins. For searching inside text, use a full-text index.",
        Learn + "t-sql/language-elements/like-transact-sql",
        "SELECT CustomerId\nFROM dbo.Customers\nWHERE Name LIKE '%hansen%';",
        "SELECT CustomerId\nFROM dbo.Customers\nWHERE Name LIKE 'hansen%';");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var like in script.All<LikePredicate>())
        {
            if (like.NotDefined) continue;
            if (like.SecondExpression.Concatenated().First() is not StringLiteral pattern || !pattern.Value.StartsWith('%')) continue;
            if (script.Columns(like.FirstExpression).FirstOrDefault() is not { } column) continue;

            yield return script.Report(Info, like,
                $"The search in {script.Text(column)} starts with %, so SQL Server has to read every row.",
                dependsOn: "how many rows the table has");
        }
    }
}

public sealed class SelectStar : Rule
{
    public override RuleInfo Info { get; } = new(
        "select-star",
        "SELECT * reads every column",
        Severity.Medium, Group.Slow,
        "Columns nobody uses are still read and sent, and an index that covers only the columns you need cannot answer the query. New columns appear in the result unasked.",
        "List the columns you need.",
        Learn + "t-sql/queries/select-transact-sql",
        "SELECT *\nFROM dbo.Orders\nWHERE CustomerId = 42;",
        "SELECT OrderId, OrderDate, Total\nFROM dbo.Orders\nWHERE CustomerId = 42;");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var star in script.All<SelectStarExpression>())
        {
            if (script.Parent(star) is not QuerySpecification query) continue;
            if (script.Parent(query) is ScalarSubquery subquery && script.Parent(subquery) is ExistsPredicate) continue;

            // A star over a CTE, a derived table or a temporary table repeats a list that is written out elsewhere.
            var prefix = star.Qualifier?.Identifiers[^1].Value;
            var tables = query.FromClause.Sources()
                .Where(t => prefix == null || t.Name().Is(prefix))
                .OfType<NamedTableReference>()
                .Where(t => !t.IsTemporary() && !script.CteNames.Contains(t.SchemaObject.BaseIdentifier.Value))
                .Select(t => script.Text(t.SchemaObject))
                .Distinct()
                .ToList();
            if (tables.Count == 0) continue;

            var isInsert = script.Ancestors(query).TakeWhile(a => a is not TSqlStatement).Any(a => a is InsertSpecification);
            yield return script.Report(Info, star, isInsert
                ? $"The INSERT breaks, or fills the wrong columns, as soon as {string.Join(" or ", tables)} gets a new column."
                : $"Reads every column of {string.Join(" and ", tables)}.");
        }
    }
}

public sealed class ScalarFunctionPerRow : Rule
{
    /// <summary>Methods of the xml, geography, geometry and hierarchyid types look the same to the parser.</summary>
    private static readonly HashSet<string> TypeMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "value", "query", "exist", "nodes", "modify", "ToString", "GetAncestor", "GetDescendant", "GetLevel", "IsDescendantOf",
        "GetReparentedValue", "Read", "Write", "Parse", "Reduce", "MakeValid", "BufferWithTolerance", "EnvelopeAngle", "Filter",
    };

    public override RuleInfo Info { get; } = new(
        "scalar-function",
        "Your own function runs once per row",
        Severity.Medium, Group.Slow,
        "A scalar function is called separately for each row and can keep the whole query from running in parallel. SQL Server 2019 and later can avoid this for simple functions, but not for all.",
        "Put the logic in the query itself, or turn the function into an inline table-valued function and use CROSS APPLY.",
        Learn + "relational-databases/user-defined-functions/scalar-udf-inlining",
        "SELECT OrderId, dbo.fn_Discount(CustomerId) AS Discount\nFROM dbo.Orders;",
        "SELECT o.OrderId, d.Discount\nFROM dbo.Orders AS o\nCROSS APPLY dbo.tvf_Discount(o.CustomerId) AS d;");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var call in script.All<FunctionCall>())
        {
            if (call.CallTarget is not MultiPartIdentifierCallTarget) continue;
            var name = call.FunctionName.Value;
            if (TypeMethods.Contains(name) || name.StartsWith("ST", StringComparison.Ordinal)) continue;
            if (script.Enclosing<QuerySpecification>(call)?.FromClause == null && script.Enclosing<UpdateDeleteSpecificationBase>(call) == null) continue;

            var function = script.Text(call)[..(call.FunctionName.StartOffset + call.FunctionName.FragmentLength - call.StartOffset)];
            var inFilter = script.Enclosing<WhereClause>(call) != null;
            yield return script.Report(Info, call,
                inFilter
                    ? $"{function} has to run for every row before the filter can decide, and no index can help."
                    : $"{function} can run once for every row of the result.",
                severity: inFilter ? Severity.High : null,
                dependsOn: "whether your SQL Server version can inline the function");
        }
    }
}

public sealed class RowByRow : Rule
{
    public override RuleInfo Info { get; } = new(
        "row-by-row",
        "Works through rows one at a time",
        Severity.Medium, Group.Slow,
        "SQL Server is built to handle whole sets of rows. A loop pays the cost of a statement for each row, which turns seconds into hours on large tables.",
        "Try to say it in one statement: UPDATE ... FROM, a window function or a recursive CTE. For big changes, work in batches of a few thousand rows.",
        Learn + "relational-databases/cursors",
        "DECLARE order_cursor CURSOR LOCAL FAST_FORWARD FOR\n    SELECT OrderId FROM dbo.Orders WHERE Status = 'New';",
        "UPDATE dbo.Orders\nSET Status = 'Ready'\nWHERE Status = 'New';");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var cursor in script.All<DeclareCursorStatement>())
            yield return script.Report(Info, cursor, cursor.CursorDefinition?.Select ?? (TSqlFragment)cursor,
                $"The cursor {cursor.Name.Value} handles one row at a time.",
                dependsOn: "whether the work can be written as one statement");

        foreach (var loop in script.All<WhileStatement>())
        {
            if (script.Below(loop.Predicate).Prepend(loop.Predicate).OfType<GlobalVariableExpression>().Any(v => v.Name.Is("@@FETCH_STATUS"))) continue;
            var inside = script.Below(loop.Statement).Prepend(loop.Statement).ToList();
            if (inside.Any(n => n is WaitForStatement or FetchCursorStatement)) continue;

            var changes = inside.OfType<DataModificationSpecification>().ToList();
            if (changes.Count == 0 || changes.Any(IsBatch)) continue;

            yield return script.Report(Info, loop, loop.Predicate, "This loop runs its statements once for each round.",
                dependsOn: "whether the work can be written as one statement");
        }
    }

    /// <summary>DELETE TOP (5000) in a loop is the recommended way to change many rows, not a problem.</summary>
    private static bool IsBatch(DataModificationSpecification change) =>
        change.TopRowFilter is { } top && top.Expression.Bare() is not IntegerLiteral { Value: "1" };
}

public sealed class OptionalParameter : Rule
{
    public override RuleInfo Info { get; } = new(
        "optional-parameter",
        "One plan for every combination of filters",
        Severity.Medium, Group.Slow,
        "SQL Server keeps one plan for the query and it has to work when the parameter is empty too. That usually means reading the whole table even when you search for a single row.",
        "Add OPTION (RECOMPILE), so that each call gets a plan for the filters it really uses. SQL Server 2025 can solve some of these cases on its own.",
        Learn + "relational-databases/performance/optional-parameter-optimization",
        "SELECT OrderId\nFROM dbo.Orders\nWHERE (@customer IS NULL OR CustomerId = @customer);",
        "SELECT OrderId\nFROM dbo.Orders\nWHERE (@customer IS NULL OR CustomerId = @customer)\nOPTION (RECOMPILE);");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var condition in script.All<BooleanExpression>())
        {
            if (Parameter(condition) is not { } parameter) continue;
            if (script.Enclosing<WhereClause>(condition) == null && script.Enclosing<QualifiedJoin>(condition) == null) continue;

            var statement = script.Enclosing<TSqlStatement>(condition);
            var query = statement as StatementWithCtesAndXmlNamespaces;
            if (query?.OptimizerHints.Any(h => h.HintKind == OptimizerHintKind.Recompile) == true) continue;

            yield return script.Report(Info, condition,
                $"The same plan has to work with and without a value in {parameter}.",
                fix: query is { OptimizerHints.Count: 0 } ? AddRecompile(script, query) : null);
        }
    }

    private static string? Parameter(BooleanExpression condition)
    {
        // @p IS NULL OR Column = @p
        if (condition is BooleanBinaryExpression { BinaryExpressionType: BooleanBinaryExpressionType.Or } or)
        {
            return Test(or.FirstExpression, or.SecondExpression) ?? Test(or.SecondExpression, or.FirstExpression);

            static string? Test(BooleanExpression nullCheck, BooleanExpression filter) =>
                nullCheck.Bare() is BooleanIsNullExpression { IsNot: false } check && check.Expression.Bare() is VariableReference variable
                && filter.Bare() is BooleanComparisonExpression comparison
                && (Uses(comparison.FirstExpression, variable.Name) || Uses(comparison.SecondExpression, variable.Name))
                    ? variable.Name : null;
        }

        // Column = ISNULL(@p, Column), also written with COALESCE
        if (condition is BooleanComparisonExpression { ComparisonType: BooleanComparisonType.Equals } equals)
        {
            return Test(equals.FirstExpression, equals.SecondExpression) ?? Test(equals.SecondExpression, equals.FirstExpression);

            static string? Test(ScalarExpression column, ScalarExpression fallback)
            {
                if (column.Bare() is not ColumnReferenceExpression tested) return null;
                IList<ScalarExpression> arguments = fallback.Bare() switch
                {
                    FunctionCall call when call.FunctionName.Value.Is("ISNULL") => call.Parameters,
                    CoalesceExpression coalesce => coalesce.Expressions,
                    _ => [],
                };
                return arguments is [VariableReference variable, ColumnReferenceExpression same] && same.Column().Is(tested.Column())
                    ? variable.Name : null;
            }
        }
        return null;
    }

    private static bool Uses(ScalarExpression expression, string variable) =>
        expression.Bare() is VariableReference reference && reference.Name.Is(variable);

    private static Fix AddRecompile(Script script, TSqlStatement statement)
    {
        var end = statement.StartOffset + statement.FragmentLength;
        while (end > statement.StartOffset && (script.Sql[end - 1] == ';' || char.IsWhiteSpace(script.Sql[end - 1]))) end--;
        var indent = new string(' ', Math.Max(0, statement.StartColumn - 1));
        return new Fix("Add OPTION (RECOMPILE)", [new Edit(end, 0, $"\n{indent}OPTION (RECOMPILE)")],
            "The query is compiled on every call. That is fine for a search screen, less so for something that runs hundreds of times a second.");
    }
}

public sealed class CountInsteadOfExists : Rule
{
    public override RuleInfo Info { get; } = new(
        "count-instead-of-exists",
        "Counts rows just to see if there are any",
        Severity.Low, Group.Slow,
        "To answer yes or no, the first matching row is enough. COUNT may have to read them all. SQL Server can often correct this itself, but not in every query.",
        "Use EXISTS. It also says what you mean.",
        Learn + "t-sql/language-elements/exists-transact-sql",
        "SELECT c.Name\nFROM dbo.Customers AS c\nWHERE (SELECT COUNT(*) FROM dbo.Orders AS o WHERE o.CustomerId = c.CustomerId) > 0;",
        "SELECT c.Name\nFROM dbo.Customers AS c\nWHERE EXISTS (SELECT 1 FROM dbo.Orders AS o WHERE o.CustomerId = c.CustomerId);");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var comparison in script.All<BooleanComparisonExpression>())
        {
            var (subquery, number, type) = (comparison.FirstExpression.Bare(), comparison.SecondExpression.Bare()) switch
            {
                (ScalarSubquery s, IntegerLiteral n) => (s, n, comparison.ComparisonType),
                (IntegerLiteral n, ScalarSubquery s) => (s, n, Mirrored(comparison.ComparisonType)),
                _ => (null, null, default),
            };
            if (subquery == null || AsksForAny(type, number!.Value) is not { } any) continue;
            if (subquery.QueryExpression.Simple() is not { GroupByClause: null, HavingClause: null, TopRowFilter: null, FromClause: { } from } query) continue;
            if (query.SelectElements is not [SelectScalarExpression { Expression: FunctionCall { CallTarget: null, OverClause: null } count }]) continue;
            if (!count.FunctionName.Value.Is("COUNT") && !count.FunctionName.Value.Is("COUNT_BIG")) continue;

            var countsRows = count.Parameters is [ColumnReferenceExpression { ColumnType: ColumnType.Wildcard } or Literal];
            var exists = any ? "EXISTS" : "NOT EXISTS";
            var where = query.WhereClause == null ? "" : " " + script.Text(query.WhereClause);
            yield return script.Report(Info, comparison, $"This only asks whether there is {(any ? "a row" : "no row")}, so {exists} is enough.",
                fix: countsRows
                    ? new Fix($"Use {exists}", [new Edit(comparison.StartOffset, comparison.FragmentLength, $"{exists} (SELECT 1 {script.Text(from)}{where})")])
                    : null);
        }
    }

    /// <summary>True for "at least one", false for "none", null for a real question about the number.</summary>
    private static bool? AsksForAny(BooleanComparisonType type, string number) => (type, number) switch
    {
        (BooleanComparisonType.GreaterThan, "0") or (BooleanComparisonType.GreaterThanOrEqualTo, "1")
            or (BooleanComparisonType.NotEqualToBrackets, "0") or (BooleanComparisonType.NotEqualToExclamation, "0") => true,
        (BooleanComparisonType.Equals, "0") or (BooleanComparisonType.LessThan, "1") => false,
        _ => null,
    };

    private static BooleanComparisonType Mirrored(BooleanComparisonType type) => type switch
    {
        BooleanComparisonType.GreaterThan => BooleanComparisonType.LessThan,
        BooleanComparisonType.LessThan => BooleanComparisonType.GreaterThan,
        BooleanComparisonType.GreaterThanOrEqualTo => BooleanComparisonType.LessThanOrEqualTo,
        BooleanComparisonType.LessThanOrEqualTo => BooleanComparisonType.GreaterThanOrEqualTo,
        _ => type,
    };
}

public sealed class UnionDistinct : Rule
{
    public override RuleInfo Info { get; } = new(
        "union-distinct",
        "UNION removes duplicates you may not have",
        Severity.Low, Group.Slow,
        "UNION compares all rows to remove duplicates, which takes a sort or a hash of the whole result. UNION ALL just puts the results together.",
        "If the parts cannot overlap, or duplicates do not matter, use UNION ALL.",
        Learn + "t-sql/language-elements/set-operators-union-transact-sql",
        "SELECT OrderId FROM dbo.Orders2024\nUNION\nSELECT OrderId FROM dbo.Orders2025;",
        "SELECT OrderId FROM dbo.Orders2024\nUNION ALL\nSELECT OrderId FROM dbo.Orders2025;");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var union in script.All<BinaryQueryExpression>())
        {
            if (union.BinaryQueryExpressionType != BinaryQueryExpressionType.Union || union.All) continue;

            // Mark the word UNION itself: it is the last one before the second query.
            var tokens = script.Tree.ScriptTokenStream;
            var index = union.SecondQueryExpression.FirstTokenIndex;
            while (index > union.FirstTokenIndex && tokens[index].TokenType != TSqlTokenType.Union) index--;

            yield return script.Report(Info, tokens[index], "The whole result is compared with itself to remove duplicates.",
                dependsOn: "whether the parts can return the same row");
        }
    }
}
