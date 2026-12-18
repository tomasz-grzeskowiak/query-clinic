using QueryClinic.Rules;

namespace QueryClinic.Tests;

public class FixTests
{
    [Theory]
    [InlineData("equals-null", "SELECT A FROM dbo.T WHERE B = NULL;", "SELECT A FROM dbo.T WHERE B IS NULL;")]
    [InlineData("equals-null", "SELECT A FROM dbo.T WHERE NULL <> B;", "SELECT A FROM dbo.T WHERE B IS NOT NULL;")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE YEAR(D) = 2025;", "SELECT A FROM dbo.T WHERE D >= '20250101' AND D < '20260101';")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE NOT YEAR(D) = 2025;", "SELECT A FROM dbo.T WHERE NOT (D >= '20250101' AND D < '20260101');")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE YEAR(D) > 2025;", "SELECT A FROM dbo.T WHERE D >= '20260101';")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE LEFT(B, 2) = N'DK';", "SELECT A FROM dbo.T WHERE B LIKE N'DK%';")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE ISNULL(Deleted, 0) = 0;", "SELECT A FROM dbo.T WHERE (Deleted = 0 OR Deleted IS NULL);")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE ISNULL(B, '') = 'x';", "SELECT A FROM dbo.T WHERE B = 'x';")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE YEAR(D) = 2025 AND MONTH(D) = 12 AND B = 1;", "SELECT A FROM dbo.T WHERE D >= '20251201' AND D < '20260101' AND B = 1;")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE MONTH(D) = 3 AND B = 1 AND YEAR(D) = 2025;", "SELECT A FROM dbo.T WHERE D >= '20250301' AND D < '20250401' AND B = 1;")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE DATEDIFF(DAY, D, GETDATE()) < 30;", "SELECT A FROM dbo.T WHERE D >= DATEADD(DAY, -29, CAST(GETDATE() AS date));")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE DATEDIFF(day, D, SYSDATETIME()) >= 7;", "SELECT A FROM dbo.T WHERE D < DATEADD(DAY, -6, CAST(SYSDATETIME() AS date));")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE CONVERT(varchar(7), D, 120) = '2025-03';", "SELECT A FROM dbo.T WHERE D >= '20250301' AND D < '20250401';")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE CONVERT(char(8), D, 112) = '20251231';", "SELECT A FROM dbo.T WHERE D >= '20251231' AND D < '20260101';")]
    [InlineData("dirty-read", "SELECT A FROM dbo.T WITH (NOLOCK) WHERE B = 1;", "SELECT A FROM dbo.T WHERE B = 1;")]
    [InlineData("dirty-read", "SELECT A FROM dbo.T AS t (NOLOCK);", "SELECT A FROM dbo.T AS t;")]
    [InlineData("dirty-read", "SELECT A FROM dbo.T WITH (NOLOCK, INDEX(IX)) WHERE B = 1;", "SELECT A FROM dbo.T WITH (INDEX(IX)) WHERE B = 1;")]
    [InlineData("dirty-read", "SELECT A FROM dbo.T WITH (INDEX(IX), NOLOCK);", "SELECT A FROM dbo.T WITH (INDEX(IX));")]
    [InlineData("between-dates", "SELECT A FROM dbo.T WHERE D BETWEEN '2025-01-01' AND '2025-01-31';", "SELECT A FROM dbo.T WHERE D >= '2025-01-01' AND D < '2025-02-01';")]
    [InlineData("between-dates", "SELECT A FROM dbo.T WHERE D BETWEEN '20250101' AND '20251231 23:59:59.997';", "SELECT A FROM dbo.T WHERE D >= '20250101' AND D < '20260101';")]
    [InlineData("last-identity", "SELECT @@IDENTITY AS Id;", "SELECT SCOPE_IDENTITY() AS Id;")]
    [InlineData("not-in-null", "SELECT Id FROM dbo.C WHERE Id NOT IN (SELECT CustomerId FROM dbo.O WHERE A = 1 OR B = 2);",
        "SELECT Id FROM dbo.C WHERE NOT EXISTS (SELECT 1 FROM dbo.O WHERE (A = 1 OR B = 2) AND O.CustomerId = C.Id);")]
    [InlineData("count-instead-of-exists", "IF (SELECT COUNT(*) FROM dbo.T WHERE X = 1) = 0 PRINT 'none';", "IF NOT EXISTS (SELECT 1 FROM dbo.T WHERE X = 1) PRINT 'none';")]
    [InlineData("order-by-number", "SELECT A, SUM(B) AS Total FROM dbo.T GROUP BY A ORDER BY 2 DESC;", "SELECT A, SUM(B) AS Total FROM dbo.T GROUP BY A ORDER BY Total DESC;")]
    [InlineData("optional-parameter", "SELECT A FROM dbo.T WHERE (@a IS NULL OR A = @a);", "SELECT A FROM dbo.T WHERE (@a IS NULL OR A = @a)\nOPTION (RECOMPILE);")]
    [InlineData("comma-join", "SELECT a.X FROM dbo.A a, dbo.B b, dbo.C c WHERE a.Id = b.Id AND b.Id = c.Id AND a.X > 5;",
        "SELECT a.X FROM dbo.A a\n           INNER JOIN dbo.B b ON a.Id = b.Id\n           INNER JOIN dbo.C c ON b.Id = c.Id WHERE a.X > 5;")]
    [InlineData("comma-join", "SELECT a.X FROM dbo.A a, dbo.B b WHERE a.Id = b.Id;", "SELECT a.X FROM dbo.A a\n           INNER JOIN dbo.B b ON a.Id = b.Id;")]
    public void Rewrites(string rule, string sql, string expected)
    {
        var fix = Clinic.Diagnose(sql).Findings.First(f => f.Rule == rule).Fix;
        Assert.NotNull(fix);
        var result = Clinic.Apply(sql, fix.Edits);
        Assert.Equal(expected, result);

        var after = Clinic.Diagnose(result);
        Assert.Empty(after.Errors);
        Assert.DoesNotContain(after.Findings, f => f.Rule == rule);
    }

    [Theory]
    // The inner and outer query use the same name, so the comparison would no longer reach the outer one.
    [InlineData("not-in-null", "SELECT Id FROM dbo.T WHERE Id NOT IN (SELECT ParentId FROM dbo.T);")]
    // COUNT(column) skips NULL, EXISTS does not.
    [InlineData("count-instead-of-exists", "IF (SELECT COUNT(X) FROM dbo.T) > 0 PRINT 'x';")]
    // LEFT(B, 5) = 'DK' is not the same as LIKE 'DK%'.
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE LEFT(B, 5) = 'DK';")]
    // March of any year is not a range.
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE MONTH(D) = 3;")]
    [InlineData("function-on-column", "SELECT A FROM dbo.T WHERE CONVERT(varchar(5), D, 120) = '2025-';")]
    // Without prefixes nobody can tell which table a column belongs to.
    [InlineData("comma-join", "SELECT X FROM dbo.A a, dbo.B b WHERE AId = BId;")]
    [InlineData("order-by-number", "SELECT *, 1 AS One FROM dbo.T ORDER BY 2;")]
    public void Offers_no_rewrite_when_it_could_change_the_result(string rule, string sql) =>
        Assert.Null(Clinic.Diagnose(sql).Findings.First(f => f.Rule == rule).Fix);
}
