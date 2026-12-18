using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace QueryClinic.Rules;

public sealed class MissingWhere : Rule
{
    public override RuleInfo Info { get; } = new(
        "missing-where",
        "Changes every row in the table",
        Severity.Critical, Group.Danger,
        "An UPDATE or DELETE without a WHERE clause touches the whole table. Outside a transaction there is no undo, only a restore from backup.",
        "Add a WHERE clause. If you do mean every row, say so in a comment; to empty a table, TRUNCATE TABLE is faster.",
        Learn + "t-sql/statements/delete-transact-sql",
        "DELETE FROM dbo.Orders;",
        "DELETE FROM dbo.Orders\nWHERE OrderDate < '20200101';");

    public override IEnumerable<Finding> Check(Script script)
    {
        foreach (var change in script.All<UpdateDeleteSpecificationBase>())
        {
            if (change.WhereClause != null || change.TopRowFilter != null) continue;
            if (change.Target is not NamedTableReference target) continue;

            var sources = change.FromClause.Sources().ToList();
            if (sources.Count > 1) continue; // a join already limits the rows

            var name = target.SchemaObject.BaseIdentifier.Value;
            var table = sources.SingleOrDefault(s => s.Name().Is(name)) ?? target;
            if (table is not NamedTableReference named || named.IsTemporary()) continue;
            if (script.CteNames.Contains(named.SchemaObject.BaseIdentifier.Value)) continue;

            var verb = change is DeleteSpecification ? "DELETE removes" : "UPDATE changes";
            yield return script.Report(Info, change, target, $"This {verb} every row in {script.Text(named.SchemaObject)}.");
        }
    }
}

public sealed class DynamicSql : Rule
{
    public override RuleInfo Info { get; } = new(
        "dynamic-sql",
        "Value pasted into dynamic SQL",
        Severity.Critical, Group.Danger,
        "Text that becomes part of a command can also change the command. That is SQL injection, and it fails on harmless names such as O'Brien too.",
        "Keep the command text constant and pass the value as a parameter of sp_executesql. Put table and column names through QUOTENAME().",
        Learn + "relational-databases/security/sql-injection",
        "DECLARE @sql nvarchar(max) =\n    N'SELECT UserId FROM dbo.Users WHERE Name = ''' + @name + N'''';\nEXEC (@sql);",
        "EXEC sp_executesql\n    N'SELECT UserId FROM dbo.Users WHERE Name = @name',\n    N'@name nvarchar(50)',\n    @name = @name;");

    public override IEnumerable<Finding> Check(Script script)
    {
        var assigned = Assignments(script);
        var reported = new HashSet<TSqlFragment>(ReferenceEqualityComparer.Instance);

        foreach (var command in Executed(script))
        {
            foreach (var value in Pasted(command, script, assigned, []))
            {
                if (!reported.Add(value)) continue;
                yield return script.Report(Info, value, value is FunctionCall
                    ? "QUOTENAME is for names of tables and columns. Between quotes it turns the value Anna into [Anna], which matches nothing."
                    : $"{script.Text(value)} becomes part of a command that is then executed, so its content can change what the command does.");
            }
        }
    }

    /// <summary>The text expressions handed to EXEC (...) and sp_executesql.</summary>
    private static IEnumerable<IReadOnlyList<ScalarExpression>> Executed(Script script)
    {
        foreach (var list in script.All<ExecutableStringList>())
            yield return [.. list.Strings];

        foreach (var call in script.All<ExecutableProcedureReference>())
        {
            var name = call.ProcedureReference?.ProcedureReference?.Name?.BaseIdentifier.Value;
            if (name.Is("sp_executesql") && call.Parameters.Count > 0)
                yield return [.. call.Parameters[0].ParameterValue.Concatenated()];
        }
    }

    private static Dictionary<string, List<ScalarExpression>> Assignments(Script script)
    {
        var result = new Dictionary<string, List<ScalarExpression>>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name, ScalarExpression? value)
        {
            if (name == null || value == null) return;
            if (!result.TryGetValue(name, out var list)) result[name] = list = [];
            list.Add(value);
        }

        foreach (var d in script.All<DeclareVariableElement>())
            if (d is not ProcedureParameter) Add(d.VariableName.Value, d.Value);
        foreach (var s in script.All<SetVariableStatement>()) Add(s.Variable?.Name, s.Expression);
        foreach (var s in script.All<SelectSetVariable>()) Add(s.Variable?.Name, s.Expression);
        return result;
    }

    private static IEnumerable<ScalarExpression> Pasted(
        IReadOnlyList<ScalarExpression> parts, Script script,
        Dictionary<string, List<ScalarExpression>> assigned, HashSet<string> seen)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            // N'... Name = ''' + @name: the quote in front shows that a value goes here, not a piece of SQL.
            var isValue = i > 0 && parts[i - 1].Bare() is StringLiteral before && before.Value.EndsWith('\'');
            var part = Unwrapped(parts[i]);
            if (isValue && part is FunctionCall quoted && quoted.FunctionName.Value.Is("QUOTENAME"))
            {
                yield return part;
                continue;
            }
            if (part is not VariableReference variable || script.Schema.IsNumberOrDate(variable.Name)) continue;

            if (isValue)
            {
                yield return variable;
            }
            else if (assigned.TryGetValue(variable.Name, out var values))
            {
                if (!seen.Add(variable.Name)) continue;
                foreach (var value in values)
                    foreach (var pasted in Pasted([.. value.Concatenated()], script, assigned, seen))
                        yield return pasted;
            }
            else if (parts.Count > 1)
            {
                yield return variable;
            }
        }
    }

    private static ScalarExpression Unwrapped(ScalarExpression expression) => expression.Bare() switch
    {
        CastCall cast => Unwrapped(cast.Parameter),
        ConvertCall convert => Unwrapped(convert.Parameter),
        var other => other,
    };
}
