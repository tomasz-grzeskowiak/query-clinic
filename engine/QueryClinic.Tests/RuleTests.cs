using QueryClinic.Rules;

namespace QueryClinic.Tests;

public class RuleTests
{
    public static TheoryData<string> RuleIds => [.. Clinic.Rules.Select(r => r.Info.Id)];

    private static string[] Found(string sql)
    {
        var diagnosis = Clinic.Diagnose(sql);
        Assert.Empty(diagnosis.Errors);
        return [.. diagnosis.Findings.Select(f => f.Rule).Distinct()];
    }

    [Fact]
    public void There_are_twenty_rules_with_unique_ids() =>
        Assert.Equal(20, Clinic.Rules.Select(r => r.Info.Id).Distinct().Count());

    [Theory, MemberData(nameof(RuleIds))]
    public void Catches_its_own_example_and_accepts_the_corrected_one(string id)
    {
        var rule = Clinic.Rules.Single(r => r.Info.Id == id).Info;
        Assert.Contains(id, Found(rule.Bad));
        Assert.Empty(Found(rule.Good));
    }

    [Theory]
    [InlineData("missing-where", "UPDATE o SET o.Status = 'X' FROM dbo.Orders AS o;")]
    [InlineData("dynamic-sql", "CREATE PROCEDURE dbo.P @sort nvarchar(50) AS EXEC (N'SELECT OrderId FROM dbo.Orders ORDER BY ' + @sort);")]
    [InlineData("dynamic-sql", "DECLARE @sql nvarchar(max) = N'SELECT 1'; SET @sql += N' WHERE City = ''' + @city + ''''; EXEC sp_executesql @sql;")]
    [InlineData("dynamic-sql", "DECLARE @sql nvarchar(max) = CONCAT(N'SELECT 1 FROM ', @table); EXEC sp_executesql @sql;")]
    [InlineData("dynamic-sql", "EXEC (N'SELECT 1 FROM dbo.T WHERE Name = ''' + @x + N'''');")]
    [InlineData("dynamic-sql", "DECLARE @sql nvarchar(max) = N'SELECT 1 FROM dbo.T WHERE Name = ''' + QUOTENAME(@x) + N''''; EXEC (@sql);")]
    [InlineData("not-in-null", "CREATE TABLE dbo.O (CustomerId int NULL); SELECT Id FROM dbo.C WHERE Id NOT IN (SELECT CustomerId FROM dbo.O);")]
    [InlineData("equals-null", "IF @x <> NULL PRINT 'x';")]
    [InlineData("outer-join-filtered", "SELECT a.Id FROM dbo.B AS b RIGHT JOIN dbo.A AS a ON a.Id = b.Id WHERE b.Kind IN (1, 2);")]
    [InlineData("outer-join-filtered", "SELECT a.Id FROM dbo.A AS a LEFT JOIN dbo.B AS b ON a.Id = b.Id WHERE a.X = 1 AND YEAR(b.Day) = 2025;")]
    [InlineData("top-without-order", "SELECT TOP 1 @id = OrderId FROM dbo.Orders;")]
    [InlineData("between-dates", "DECLARE @to date = '20250131'; SELECT Id FROM dbo.T WHERE At BETWEEN '20250101' AND @to;")]
    [InlineData("between-dates", "SELECT Id FROM dbo.T WHERE At BETWEEN '2025-01-01' AND '2025-01-31 23:59:59';")]
    [InlineData("dirty-read", "SELECT Id FROM dbo.T AS t (NOLOCK);")]
    [InlineData("dirty-read", "SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;")]
    [InlineData("text-without-length", "SELECT CAST(Comment AS varchar) AS Comment FROM dbo.T;")]
    [InlineData("text-without-length", "CREATE PROCEDURE dbo.P @name nvarchar AS SELECT @name AS Name;")]
    [InlineData("function-on-column", "SELECT Id FROM dbo.T WHERE UPPER(Name) = 'X';")]
    [InlineData("function-on-column", "SELECT Id FROM dbo.T WHERE Price * 1.25 > 100;")]
    [InlineData("function-on-column", "SELECT Id FROM dbo.T WHERE DATEDIFF(DAY, OrderDate, GETDATE()) < 30;")]
    [InlineData("function-on-column", "SELECT Id FROM dbo.T WHERE CONVERT(varchar(8), OrderDate, 112) = '20250101';")]
    [InlineData("function-on-column", "SELECT a.Id FROM dbo.A AS a JOIN dbo.B AS b ON LTRIM(a.Code) = b.Code + 'x';")]
    [InlineData("leading-wildcard", "SELECT Id FROM dbo.T WHERE Name LIKE '%' + @text + '%';")]
    [InlineData("select-star", "INSERT INTO dbo.Archive SELECT * FROM dbo.Orders;")]
    [InlineData("select-star", "SELECT o.*, c.Name FROM dbo.Orders AS o JOIN dbo.Customers AS c ON c.Id = o.CustomerId;")]
    [InlineData("scalar-function", "SELECT Id FROM dbo.T WHERE dbo.fn_Clean(Phone) = @phone;")]
    [InlineData("row-by-row", "WHILE @i < 100 BEGIN UPDATE dbo.T SET X = 1 WHERE Id = @i; SET @i += 1; END;")]
    [InlineData("optional-parameter", "SELECT Id FROM dbo.T WHERE City = ISNULL(@city, City);")]
    [InlineData("count-instead-of-exists", "IF (SELECT COUNT(*) FROM dbo.T WHERE X = 1) = 0 PRINT 'none';")]
    [InlineData("comma-join", "SELECT a.Id FROM dbo.A AS a, dbo.B AS b;")]
    [InlineData("order-by-number", "SELECT Name FROM dbo.A UNION ALL SELECT Name FROM dbo.B ORDER BY 1;")]
    public void Catches(string rule, string sql) => Assert.Contains(rule, Found(sql));

    [Theory]
    // Every row, but not by accident or not of a real table.
    [InlineData("missing-where", "DELETE FROM #work;")]
    [InlineData("missing-where", "DELETE TOP (1000) FROM dbo.Log;")]
    [InlineData("missing-where", "UPDATE o SET o.X = 1 FROM dbo.Orders AS o JOIN dbo.Changed AS c ON c.Id = o.Id;")]
    [InlineData("missing-where", "WITH d AS (SELECT Id FROM dbo.T WHERE X = 1) DELETE FROM d;")]
    // Constant text, numbers and quoted names cannot inject anything.
    [InlineData("dynamic-sql", "DECLARE @sql nvarchar(max) = N'SELECT 1'; EXEC (@sql);")]
    [InlineData("dynamic-sql", "DECLARE @id int = 5; EXEC (N'SELECT ' + @id);")]
    [InlineData("dynamic-sql", "DECLARE @sql nvarchar(max) = N'SELECT 1 FROM ' + QUOTENAME(@table); EXEC sp_executesql @sql;")]
    [InlineData("dynamic-sql", "DECLARE @where nvarchar(max) = N' WHERE X = @x'; DECLARE @sql nvarchar(max) = N'SELECT 1 FROM dbo.T' + @where; EXEC sp_executesql @sql, N'@x int', @x = 1;")]
    // NULL is ruled out by the filter, by the table, or there is no subquery.
    [InlineData("not-in-null", "SELECT Id FROM dbo.C WHERE Id NOT IN (SELECT CustomerId FROM dbo.O WHERE CustomerId IS NOT NULL);")]
    [InlineData("not-in-null", "CREATE TABLE dbo.O (CustomerId int NOT NULL); SELECT Id FROM dbo.C WHERE Id NOT IN (SELECT CustomerId FROM dbo.O);")]
    [InlineData("not-in-null", "CREATE TABLE dbo.O (Id int, CONSTRAINT PK_O PRIMARY KEY (Id)); SELECT Id FROM dbo.C WHERE Id NOT IN (SELECT o.Id FROM dbo.O AS o);")]
    [InlineData("not-in-null", "SELECT Id FROM dbo.C WHERE Id NOT IN (1, 2);")]
    [InlineData("equals-null", "UPDATE dbo.T SET X = NULL WHERE Id = 1;")]
    // These conditions keep the unmatched rows, or ask for them.
    [InlineData("outer-join-filtered", "SELECT a.Id FROM dbo.A AS a LEFT JOIN dbo.B AS b ON a.Id = b.Id WHERE b.Id IS NULL;")]
    [InlineData("outer-join-filtered", "SELECT a.Id FROM dbo.A AS a LEFT JOIN dbo.B AS b ON a.Id = b.Id WHERE ISNULL(b.Kind, 0) = 0;")]
    [InlineData("outer-join-filtered", "SELECT a.Id FROM dbo.A AS a LEFT JOIN dbo.B AS b ON a.Id = b.Id WHERE b.Kind = 1 OR b.Id IS NULL;")]
    [InlineData("outer-join-filtered", "SELECT a.Id FROM dbo.A AS a LEFT JOIN dbo.B AS b ON a.Id = b.Id WHERE a.Kind = 1;")]
    [InlineData("top-without-order", "IF EXISTS (SELECT TOP 1 1 FROM dbo.T) PRINT 'x';")]
    [InlineData("top-without-order", "SELECT TOP (0) Id FROM dbo.T;")]
    [InlineData("between-dates", "SELECT Id FROM dbo.T WHERE Price BETWEEN 1 AND 5;")]
    [InlineData("between-dates", "SELECT Id FROM dbo.T WHERE CAST(At AS date) BETWEEN '20250101' AND '20250131';")]
    [InlineData("between-dates", "CREATE TABLE dbo.T (Day date); SELECT Day FROM dbo.T WHERE Day BETWEEN '20250101' AND '20250131';")]
    [InlineData("text-without-length", "DECLARE @id int; SELECT CAST(@id AS varchar) AS Id;")]
    [InlineData("text-without-length", "DECLARE @x varchar(max), @y nvarchar(10);")]
    // SQL Server can search an index on the column in all of these.
    [InlineData("function-on-column", "SELECT Id FROM dbo.T WHERE CAST(OrderDate AS date) = '20250101';")]
    [InlineData("function-on-column", "SELECT Id FROM dbo.T WHERE OrderDate >= DATEADD(DAY, -30, SYSDATETIME());")]
    [InlineData("function-on-column", "SELECT a.Id FROM dbo.A AS a JOIN dbo.B AS b ON a.Code = UPPER(b.Code);")]
    [InlineData("function-on-column", "SELECT YEAR(OrderDate) AS Y FROM dbo.T GROUP BY YEAR(OrderDate) HAVING COUNT(*) > 5;")]
    [InlineData("leading-wildcard", "SELECT Id FROM dbo.T WHERE Name LIKE 'a%b';")]
    [InlineData("select-star", "SELECT COUNT(*) AS N FROM dbo.T;")]
    [InlineData("select-star", "SELECT Id FROM dbo.T AS t WHERE EXISTS (SELECT * FROM dbo.U AS u WHERE u.Id = t.Id);")]
    [InlineData("select-star", "WITH x AS (SELECT Id FROM dbo.T) SELECT * FROM x;")]
    [InlineData("scalar-function", "SELECT t.c.value('@id', 'int') AS Id FROM @x.nodes('/r') AS t(c);")]
    [InlineData("scalar-function", "SELECT Place.STDistance(@here) AS Meters FROM dbo.Shops;")]
    [InlineData("scalar-function", "DECLARE @x int = dbo.fn_Once(1);")]
    [InlineData("row-by-row", "WHILE @@ROWCOUNT > 0 DELETE TOP (5000) FROM dbo.Log WHERE At < '20200101';")]
    [InlineData("optional-parameter", "SELECT Id FROM dbo.T WHERE (@a IS NULL OR A = @a) OPTION (RECOMPILE);")]
    [InlineData("count-instead-of-exists", "SELECT Id FROM dbo.C AS c WHERE (SELECT COUNT(*) FROM dbo.O AS o WHERE o.C = c.Id) > 5;")]
    [InlineData("union-distinct", "SELECT A FROM dbo.X UNION ALL SELECT A FROM dbo.Y;")]
    [InlineData("comma-join", "SELECT n.c.value('.', 'int') AS V FROM dbo.Docs AS d, d.Doc.nodes('/a') AS n(c);")]
    [InlineData("order-by-number", "SELECT ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS N FROM dbo.T;")]
    [InlineData("dirty-read", "SELECT Id FROM dbo.T WHERE Note = 'WITH (NOLOCK)'; -- was WITH (NOLOCK)")]
    public void Leaves_alone(string rule, string sql) => Assert.DoesNotContain(rule, Found(sql));

    [Fact]
    public void The_table_definition_turns_a_maybe_into_a_definite_answer()
    {
        const string query = "SELECT Id FROM dbo.C WHERE Id NOT IN (SELECT CustomerId FROM dbo.O);";
        Assert.NotNull(Clinic.Diagnose(query).Findings.Single().DependsOn);
        Assert.Null(Clinic.Diagnose("CREATE TABLE dbo.O (CustomerId int);\n" + query).Findings.Single().DependsOn);
    }

    [Fact]
    public void A_finding_points_at_the_exact_text()
    {
        const string sql = "SELECT OrderId\nFROM dbo.Orders\nWHERE YEAR(OrderDate) = 2025;";
        var finding = Clinic.Diagnose(sql).Findings.Single();
        Assert.Equal("YEAR(OrderDate)", sql.Substring(finding.Start, finding.Length));
        Assert.Equal((3, 7), (finding.Line, finding.Column));
    }

    [Fact]
    public void The_most_urgent_finding_comes_first()
    {
        var findings = Clinic.Diagnose("SELECT * FROM dbo.A ORDER BY 1; DELETE FROM dbo.B;").Findings;
        Assert.Equal("missing-where", findings[0].Rule);
        Assert.Equal(findings.Select(f => f.Severity).Order(), findings.Select(f => f.Severity));
    }
}
