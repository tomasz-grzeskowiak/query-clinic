using Microsoft.SqlServer.TransactSql.ScriptDom;
using QueryClinic.Rules;

namespace QueryClinic.Tests;

public class ClinicTests
{
    public static TheoryData<string> Scripts =>
        [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Scripts"), "*.sql").Select(p => Path.GetFileName(p)!).Order()];

    [Theory, MemberData(nameof(Scripts))]
    public void Reads_real_world_scripts(string file)
    {
        var sql = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scripts", file));
        var diagnosis = Clinic.Diagnose(sql);
        Assert.Empty(diagnosis.Errors);
        Assert.True(diagnosis.Statements > 0);

        foreach (var finding in diagnosis.Findings.Where(f => f.Fix != null))
            Assert.Empty(Clinic.Diagnose(Clinic.Apply(sql, finding.Fix!.Edits)).Errors);

        // Every node has to lie inside its parent, or the rules would look at the wrong part of the query.
        var script = Script.Parse(sql, out _)!;
        foreach (var node in script.All<TSqlFragment>().Where(n => n.FirstTokenIndex >= 0))
            if (script.Parent(node) is { } parent)
                Assert.InRange(node.FirstTokenIndex, parent.FirstTokenIndex, parent.LastTokenIndex);
    }

    [Fact]
    public void A_syntax_error_has_a_place_and_the_message_of_sql_server()
    {
        var error = Clinic.Diagnose("SELECT a\nFROM t WHERE a = = 1").Errors.First();
        Assert.Equal((2, 18), (error.Line, error.Column));
        Assert.Equal("Incorrect syntax near '='.", error.Message);
    }

    [Theory]
    [InlineData("SELECT `a` FROM t", "MySQL")]
    [InlineData("SELECT a FROM t LIMIT 10", "TOP")]
    [InlineData("SELECT '5'::int", "CAST")]
    [InlineData("SELECT a FROM t WHERE a ILIKE 'x'", "LIKE")]
    public void Recognises_other_databases(string sql, string hint) =>
        Assert.Contains(hint, Clinic.Diagnose(sql).DialectHint);

    private const string Original = "SELECT OrderId, Total FROM dbo.Orders WHERE YEAR(OrderDate) = 2025 AND CustomerId = @c;";

    [Fact]
    public void A_good_rewrite_passes()
    {
        var check = Clinic.Compare(Original, "SELECT o.OrderId, o.Total FROM Orders AS o WHERE o.OrderDate >= '20250101' AND o.OrderDate < '20260101' AND o.CustomerId = @c;");
        Assert.True(check.Passed);
        Assert.Equal(["function-on-column"], check.Resolved);
    }

    [Theory]
    [InlineData("SELECT OrderId, Total FROM dbo.Orders WHERE OrderYear = 2025 AND OrderDate > 1 AND CustomerId = @c;")] // invented column
    [InlineData("SELECT OrderId, Total FROM dbo.OrderHistory WHERE OrderDate >= '20250101' AND CustomerId = @c;")] // other table
    [InlineData("SELECT OrderId FROM dbo.Orders WHERE OrderDate >= '20250101' AND CustomerId = @c;")] // lost a result column
    [InlineData("SELECT OrderId, Total FROM dbo.Orders WHERE OrderDate >= '20250101';")] // lost the parameter
    [InlineData("SELECT OrderId, Total FROM dbo.Orders WHERE YEAR(OrderDate) = 2025 AND CustomerId = @c;")] // solved nothing
    [InlineData("SELECT OrderId, Total FROM dbo.Orders WITH (NOLOCK) WHERE OrderDate >= '20250101' AND CustomerId = @c;")] // new problem
    [InlineData("SELECT OrderId, Total FROM dbo.Orders WHERE OrderDate >= ")] // broken
    [InlineData("DELETE FROM dbo.Orders WHERE OrderDate >= '20250101' AND CustomerId = @c;")] // something else entirely
    [InlineData("")]
    public void A_bad_rewrite_does_not_pass(string rewritten) => Assert.False(Clinic.Compare(Original, rewritten).Passed);

    // Both came from a small language model that was asked to correct the query, and both look fine at first sight.
    [Theory]
    [InlineData(
        "SELECT c.Name, COUNT(o.OrderId) AS N FROM dbo.Customers AS c LEFT JOIN dbo.Orders AS o ON o.CustomerId = c.CustomerId WHERE o.Status = 'Open' AND c.Country = 'DK' GROUP BY c.Name;",
        "SELECT c.Name, COUNT(o.OrderId) AS N FROM dbo.Customers AS c LEFT JOIN dbo.Orders AS o ON o.CustomerId = c.CustomerId AND o.Status = 'Open' GROUP BY c.Name;")]
    [InlineData(
        "SELECT o.OrderId, o.Total FROM dbo.Orders AS o WHERE YEAR(o.OrderDate) = 2025 ORDER BY 2 DESC;",
        "SELECT o.OrderId, o.Total FROM dbo.Orders AS o WHERE o.OrderDate >= '20250101' AND o.OrderDate < '20260101' ORDER BY o.OrderDate DESC;")]
    public void Notices_a_lost_filter_and_another_sort_order(string original, string rewritten)
    {
        var check = Clinic.Compare(original, rewritten);
        Assert.False(check.Passed);
        Assert.True(check.LostFilters.Contains("Country") && check.LostValues.Contains("DK") || !check.SameOrder);
    }

    [Fact]
    public void All_ready_made_rewrites_pass_the_check()
    {
        foreach (var rule in Clinic.Rules.Select(r => r.Info))
            foreach (var fix in Clinic.Diagnose(rule.Bad).Findings.Where(f => f.Fix != null))
                Assert.True(Clinic.Compare(rule.Bad, Clinic.Apply(rule.Bad, fix.Fix!.Edits)).Passed, rule.Id);
    }

    [Fact]
    public void Hides_the_data_and_keeps_the_query()
    {
        const string sql = """
            -- for Anna Jensen
            SELECT TOP 10 Name FROM dbo.Customers
            WHERE Email = N'anna@example.com' AND Name LIKE '%jensen%' AND Cpr = 0101901234
              AND Born BETWEEN '1990-01-01' AND '1990-12-31' AND YEAR(Created) = 2025 AND Other = N'anna@example.com';
            """;
        var hidden = Clinic.HideValues(sql);
        Assert.Equal("""
            SELECT TOP 10 Name FROM dbo.Customers
            WHERE Email = N'text1' AND Name LIKE '%text2%' AND Cpr = 1001
              AND Born BETWEEN '2001-01-01' AND '2001-01-02' AND YEAR(Created) = 2025 AND Other = N'text1';
            """, hidden);
        Assert.Empty(Clinic.Diagnose(hidden).Errors);
    }

    [Fact]
    public void Hides_values_inside_dynamic_sql_but_not_the_command()
    {
        Assert.Equal("EXEC (N'SELECT Id FROM dbo.Users WHERE Name = ''text1'' AND Id = 1001');",
            Clinic.HideValues("EXEC (N'SELECT Id FROM dbo.Users WHERE Name = ''Anna'' AND Id = 123456');"));
        Assert.Equal("SELECT 'text1' AS T;", Clinic.HideValues("SELECT 'With love from Anna' AS T;"));
    }

    [Fact]
    public void Hides_values_even_when_the_query_has_an_error() =>
        Assert.DoesNotContain("Anna", Clinic.HideValues("SELECT FROM WHERE Name = 'Anna'"));
}
