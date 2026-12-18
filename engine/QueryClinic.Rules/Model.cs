namespace QueryClinic.Rules;

/// <summary>How soon a finding should be dealt with.</summary>
public enum Severity { Critical, High, Medium, Low }

/// <summary>What kind of harm the pattern does.</summary>
public enum Group { Danger, WrongResult, Slow, Readability }

/// <summary>
/// One rule as the page presents it. <see cref="Bad"/> and <see cref="Good"/> are shown to the reader
/// and are also the rule's own test cases: the first has to be caught, the second has to stay quiet.
/// </summary>
public sealed record RuleInfo(
    string Id,
    string Title,
    Severity Severity,
    Group Group,
    string Why,
    string Advice,
    string Docs,
    string Bad,
    string Good);

public sealed record Edit(int Start, int Length, string Text);

/// <summary>A ready-made change to the text. <see cref="Note"/> says what to know before using it.</summary>
public sealed record Fix(string Label, IReadOnlyList<Edit> Edits, string? Note = null);

/// <param name="Advice">Advice for this exact case, when the general advice of the rule is too broad.</param>
/// <param name="DependsOn">What the script alone cannot answer, for example whether a column allows NULL.</param>
public sealed record Finding(
    string Rule,
    Severity Severity,
    int Start,
    int Length,
    int Line,
    int Column,
    string Message,
    string? Advice = null,
    string? DependsOn = null,
    Fix? Fix = null);

public sealed record SyntaxProblem(int Line, int Column, int Start, string Message);

public sealed record Diagnosis(
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<SyntaxProblem> Errors,
    string? DialectHint,
    int Statements,
    IReadOnlyList<string> Tables);

/// <summary>What can be checked about a rewritten query without running it.</summary>
public sealed record Comparison(
    bool Parses,
    string? Error,
    bool SameKind,
    IReadOnlyList<string> MissingTables,
    IReadOnlyList<string> AddedTables,
    IReadOnlyList<string> MissingColumns,
    IReadOnlyList<string> AddedColumns,
    IReadOnlyList<string> LostFilters,
    IReadOnlyList<string> LostValues,
    IReadOnlyList<string> MissingVariables,
    bool SameOutput,
    bool SameOrder,
    IReadOnlyList<string> Resolved,
    IReadOnlyList<string> Remaining,
    IReadOnlyList<string> Introduced,
    bool Passed);
