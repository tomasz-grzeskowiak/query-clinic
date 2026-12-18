using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace QueryClinic.Rules;

/// <summary>
/// A parsed script with the things ScriptDom leaves out: parents, subtrees as ranges,
/// and what the script itself says about its tables.
/// </summary>
public sealed class Script
{
    /// <summary>Functions whose first argument is a date part such as DAY, which the parser reports as a column.</summary>
    private static readonly HashSet<string> DatePartFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "DATEADD", "DATEDIFF", "DATEDIFF_BIG", "DATENAME", "DATEPART", "DATETRUNC", "DATE_BUCKET",
    };

    private readonly TSqlFragment[] _nodes;
    private readonly int[] _parent;
    private readonly int[] _end;
    private readonly Dictionary<TSqlFragment, int> _index;

    private Script(string sql, TSqlScript tree)
    {
        Sql = sql;
        Tree = tree;

        var collector = new Collector();
        tree.Accept(collector);
        _nodes = [.. collector.Nodes];
        _parent = new int[_nodes.Length];
        _end = new int[_nodes.Length];
        _index = new Dictionary<TSqlFragment, int>(_nodes.Length, ReferenceEqualityComparer.Instance);

        // Nodes arrive parent first, so the parent is the innermost open node that covers this one.
        var open = new Stack<int>();
        for (var i = 0; i < _nodes.Length; i++)
        {
            var node = _nodes[i];
            while (open.Count > 1 && !Covers(_nodes[open.Peek()], node)) _end[open.Pop()] = i;
            _parent[i] = open.Count > 0 ? open.Peek() : -1;
            _index[node] = i;
            open.Push(i);
        }
        while (open.Count > 0) _end[open.Pop()] = _nodes.Length;

        Schema = new Schema(this);
        CteNames = All<CommonTableExpression>()
            .Select(c => c.ExpressionName.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public string Sql { get; }
    public TSqlScript Tree { get; }
    public Schema Schema { get; }
    public IReadOnlySet<string> CteNames { get; }

    /// <summary>Parses T-SQL with the grammar of SQL Server 2025. Returns null when there are syntax errors.</summary>
    public static Script? Parse(string sql, out IReadOnlyList<SyntaxProblem> errors)
    {
        var parser = new TSql170Parser(initialQuotedIdentifiers: true);
        var tree = parser.Parse(new StringReader(sql), out var found);
        errors = [.. found.Select(e => new SyntaxProblem(e.Line, e.Column, e.Offset, e.Message))];
        return errors.Count == 0 && tree is TSqlScript script ? new Script(sql, script) : null;
    }

    public IEnumerable<T> All<T>() where T : TSqlFragment => _nodes.OfType<T>();

    /// <summary>Everything below a node, in the order it is written, without the node itself.</summary>
    public IEnumerable<TSqlFragment> Below(TSqlFragment node)
    {
        var i = _index[node];
        for (var k = i + 1; k < _end[i]; k++) yield return _nodes[k];
    }

    /// <summary>Like <see cref="Below"/>, but stays out of nested queries.</summary>
    public IEnumerable<TSqlFragment> BelowInSameQuery(TSqlFragment node)
    {
        var i = _index[node];
        for (var k = i; k < _end[i]; k++)
        {
            if (k > i && _nodes[k] is QueryExpression)
            {
                k = _end[k] - 1;
                continue;
            }
            yield return _nodes[k];
        }
    }

    public TSqlFragment? Parent(TSqlFragment node) => _parent[_index[node]] is var p and >= 0 ? _nodes[p] : null;

    public IEnumerable<TSqlFragment> Ancestors(TSqlFragment node)
    {
        for (var p = Parent(node); p != null; p = Parent(p)) yield return p;
    }

    public T? Enclosing<T>(TSqlFragment node) where T : TSqlFragment => Ancestors(node).OfType<T>().FirstOrDefault();

    public string Text(TSqlFragment node) => Sql.Substring(node.StartOffset, node.FragmentLength);

    /// <summary>Real column references in an expression; DAY in DATEADD(DAY, ...) is not one.</summary>
    public IEnumerable<ColumnReferenceExpression> Columns(TSqlFragment node, bool nestedQueries = false) =>
        (nestedQueries ? Below(node).Prepend(node) : BelowInSameQuery(node))
        .OfType<ColumnReferenceExpression>()
        .Where(c => c.ColumnType == ColumnType.Regular && c.MultiPartIdentifier is { Count: > 0 } && !IsDatePart(c));

    private bool IsDatePart(ColumnReferenceExpression column) =>
        column.MultiPartIdentifier.Count == 1
        && Parent(column) is FunctionCall call
        && DatePartFunctions.Contains(call.FunctionName.Value)
        && call.Parameters.Count > 0
        && ReferenceEquals(call.Parameters[0], column);

    public Finding Report(RuleInfo rule, TSqlFragment at, string message, Severity? severity = null,
        string? advice = null, string? dependsOn = null, Fix? fix = null) =>
        Report(rule, at.StartOffset, at.FragmentLength, at.StartLine, at.StartColumn, message, severity, advice, dependsOn, fix);

    /// <summary>Marks everything from the start of one node to the end of another.</summary>
    public Finding Report(RuleInfo rule, TSqlFragment from, TSqlFragment to, string message, Severity? severity = null,
        string? advice = null, string? dependsOn = null, Fix? fix = null) =>
        Report(rule, from.StartOffset, to.StartOffset + to.FragmentLength - from.StartOffset, from.StartLine, from.StartColumn,
            message, severity, advice, dependsOn, fix);

    public Finding Report(RuleInfo rule, TSqlParserToken token, string message, string? dependsOn = null) =>
        Report(rule, token.Offset, token.Text.Length, token.Line, token.Column, message, null, null, dependsOn, null);

    private Finding Report(RuleInfo rule, int start, int length, int line, int column, string message,
        Severity? severity, string? advice, string? dependsOn, Fix? fix)
    {
        while (length > 0 && (Sql[start + length - 1] == ';' || char.IsWhiteSpace(Sql[start + length - 1]))) length--;
        return new Finding(rule.Id, severity ?? rule.Severity, start, length, line, column, message, advice, dependsOn, fix);
    }

    private static bool Covers(TSqlFragment outer, TSqlFragment inner) =>
        inner.FirstTokenIndex < 0
        || outer.FirstTokenIndex <= inner.FirstTokenIndex && outer.LastTokenIndex >= inner.LastTokenIndex;

    private sealed class Collector : TSqlFragmentVisitor
    {
        public List<TSqlFragment> Nodes { get; } = [];
        public override void Visit(TSqlFragment node) => Nodes.Add(node);
    }
}
