using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace QueryClinic.Rules;

/// <summary>Small questions about pieces of the tree that several rules ask.</summary>
public static class Syntax
{
    public static ScalarExpression Bare(this ScalarExpression expression) =>
        expression is ParenthesisExpression p ? p.Expression.Bare() : expression;

    public static BooleanExpression Bare(this BooleanExpression expression) =>
        expression is BooleanParenthesisExpression p ? p.Expression.Bare() : expression;

    /// <summary>The conditions joined by AND at the top level.</summary>
    public static IEnumerable<BooleanExpression> Conjuncts(this BooleanExpression? condition) => condition?.Bare() switch
    {
        null => [],
        BooleanBinaryExpression { BinaryExpressionType: BooleanBinaryExpressionType.And } and =>
            and.FirstExpression.Conjuncts().Concat(and.SecondExpression.Conjuncts()),
        _ => [condition],
    };

    /// <summary>The tables and other row sources of a FROM clause, with joins taken apart.</summary>
    public static IEnumerable<TableReference> Sources(this FromClause? from) =>
        from?.TableReferences.SelectMany(Sources) ?? [];

    public static IEnumerable<TableReference> Sources(this TableReference table) => table switch
    {
        JoinTableReference join => join.FirstTableReference.Sources().Concat(join.SecondTableReference.Sources()),
        JoinParenthesisTableReference p => p.Join.Sources(),
        _ => [table],
    };

    /// <summary>The name a column has to be qualified with: the alias, or the table name.</summary>
    public static string? Name(this TableReference table) => table switch
    {
        TableReferenceWithAlias { Alias: { } alias } => alias.Value,
        NamedTableReference named => named.SchemaObject.BaseIdentifier.Value,
        VariableTableReference variable => variable.Variable.Name,
        _ => null,
    };

    public static bool Is(this string? name, string? other) => string.Equals(name, other, StringComparison.OrdinalIgnoreCase);

    public static string Column(this ColumnReferenceExpression column) => column.MultiPartIdentifier.Identifiers[^1].Value;

    public static string? Qualifier(this ColumnReferenceExpression column) =>
        column.MultiPartIdentifier.Count > 1 ? column.MultiPartIdentifier.Identifiers[^2].Value : null;

    public static bool IsTemporary(this NamedTableReference table) =>
        table.SchemaObject.BaseIdentifier.Value.StartsWith('#');

    /// <summary>The parts of 'a' + @b + 'c', also when written as CONCAT('a', @b, 'c').</summary>
    public static IEnumerable<ScalarExpression> Concatenated(this ScalarExpression expression) => expression.Bare() switch
    {
        BinaryExpression { BinaryExpressionType: BinaryExpressionType.Add } add =>
            add.FirstExpression.Concatenated().Concat(add.SecondExpression.Concatenated()),
        FunctionCall call when call.CallTarget == null && call.FunctionName.Value.Is("CONCAT") =>
            call.Parameters.SelectMany(Concatenated),
        var other => [other],
    };

    public static string Quote(this Identifier identifier) => identifier.QuoteType switch
    {
        QuoteType.SquareBracket => $"[{identifier.Value.Replace("]", "]]")}]",
        QuoteType.DoubleQuote => $"\"{identifier.Value.Replace("\"", "\"\"")}\"",
        _ => identifier.Value,
    };

    public static QuerySpecification? Simple(this QueryExpression? query) => query switch
    {
        QuerySpecification specification => specification,
        QueryParenthesisExpression p => p.QueryExpression.Simple(),
        _ => null,
    };
}
