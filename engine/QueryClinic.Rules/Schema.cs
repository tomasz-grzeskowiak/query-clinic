using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace QueryClinic.Rules;

public sealed record ColumnFacts(string Type, bool Nullable);

/// <summary>
/// What the script says about its own tables and variables. Pasting the CREATE TABLE next to a query
/// turns "it depends on the column" into a definite answer.
/// </summary>
public sealed class Schema
{
    private static readonly HashSet<string> NumberOrDate = new(StringComparer.OrdinalIgnoreCase)
    {
        "bit", "tinyint", "smallint", "int", "bigint", "decimal", "numeric", "money", "smallmoney", "float", "real",
        "date", "time", "datetime", "datetime2", "smalldatetime", "datetimeoffset", "uniqueidentifier",
    };

    private readonly Dictionary<string, Dictionary<string, ColumnFacts>> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Script _script;

    internal Schema(Script script)
    {
        _script = script;
        foreach (var table in script.All<CreateTableStatement>())
            if (table.Definition != null) Add(table.SchemaObjectName.BaseIdentifier.Value, table.Definition);
        foreach (var table in script.All<DeclareTableVariableBody>())
            if (table.VariableName != null) Add(table.VariableName.Value, table.Definition);
        foreach (var variable in script.All<DeclareVariableElement>())
            _variables[variable.VariableName.Value] = TypeName(variable.DataType);
    }

    public string? TypeOf(string variable) => _variables.GetValueOrDefault(variable);

    public static bool IsNumberOrDateType(string type) => NumberOrDate.Contains(type);

    public bool IsNumberOrDate(string variable) => TypeOf(variable) is { } type && IsNumberOrDateType(type);

    public static string TypeName(DataTypeReference? type) => type?.Name?.BaseIdentifier.Value.ToLowerInvariant() ?? "";

    /// <summary>The row source a column belongs to, as far as the names in the query tell.</summary>
    public TableReference? SourceOf(ColumnReferenceExpression column)
    {
        foreach (var scope in Scopes(column))
        {
            var sources = scope.ToList();
            if (column.Qualifier() is { } qualifier)
            {
                if (sources.FirstOrDefault(t => t.Name().Is(qualifier)) is { } match) return match;
                continue;
            }
            if (sources.Count == 1) return sources[0];
            var known = sources.Where(t => Facts(t, column.Column()) != null).ToList();
            return known.Count == 1 ? known[0] : null;
        }
        return null;
    }

    public ColumnFacts? FactsOf(ColumnReferenceExpression column) =>
        SourceOf(column) is { } source ? Facts(source, column.Column()) : null;

    private ColumnFacts? Facts(TableReference source, string column)
    {
        var table = source switch
        {
            NamedTableReference named => named.SchemaObject.BaseIdentifier.Value,
            VariableTableReference variable => variable.Variable.Name,
            _ => null,
        };
        return table != null && _tables.TryGetValue(table, out var columns) ? columns.GetValueOrDefault(column) : null;
    }

    /// <summary>The FROM clauses a column can see, innermost first.</summary>
    private IEnumerable<IEnumerable<TableReference>> Scopes(TSqlFragment node)
    {
        foreach (var ancestor in _script.Ancestors(node))
        {
            if (ancestor is QuerySpecification { FromClause: { } from }) yield return from.Sources();
            if (ancestor is UpdateDeleteSpecificationBase change)
                yield return change.FromClause != null ? change.FromClause.Sources() : [change.Target];
        }
    }

    private void Add(string name, TableDefinition definition)
    {
        var keys = definition.TableConstraints.OfType<UniqueConstraintDefinition>()
            .Where(c => c.IsPrimaryKey)
            .SelectMany(c => c.Columns)
            .Select(c => c.Column.Column())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        _tables[name] = definition.ColumnDefinitions
            .GroupBy(c => c.ColumnIdentifier.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Describe(g.First(), keys), StringComparer.OrdinalIgnoreCase);
    }

    private static ColumnFacts Describe(ColumnDefinition column, HashSet<string> keys)
    {
        var required = keys.Contains(column.ColumnIdentifier.Value)
            || column.IdentityOptions != null
            || column.Constraints.Any(c => c is NullableConstraintDefinition { Nullable: false }
                or UniqueConstraintDefinition { IsPrimaryKey: true });
        return new ColumnFacts(TypeName(column.DataType), !required);
    }
}
