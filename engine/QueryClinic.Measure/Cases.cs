/// <param name="Rule">The rule that has to find something in <paramref name="Before"/>.</param>
/// <param name="After">Null when Query Clinic writes the fix itself. Otherwise the advice of the rule, followed by hand.</param>
/// <param name="SameRows">True for slow queries, where the fix may not change the result.</param>
/// <param name="Undo">Puts the data back after a change.</param>
/// <param name="Compatibility">The version the optimizer should behave like: 160 is SQL Server 2022, 170 is 2025.</param>
/// <param name="Setting">What is special about this measurement, for the reader.</param>
internal sealed record Case(
    string Rule, string Before, string? After = null, bool SameRows = true, string? Undo = null, int Compatibility = 170, string? Setting = null);

internal static class Cases
{
    /// <summary>The value of @customer, for the query that uses it.</summary>
    public const int Customer = 4242;

    private const string OptionalCustomer =
        "SELECT OrderId, OrderDate, Total\nFROM dbo.Orders\nWHERE (@customer IS NULL OR CustomerId = @customer);";

    private const string Loop =
        """
        DECLARE @id int;
        DECLARE new_orders CURSOR LOCAL FAST_FORWARD FOR
            SELECT OrderId FROM dbo.Orders WHERE Status = 'New';
        OPEN new_orders;
        FETCH NEXT FROM new_orders INTO @id;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            UPDATE dbo.Orders SET Status = 'Ready' WHERE OrderId = @id;
            FETCH NEXT FROM new_orders INTO @id;
        END;
        CLOSE new_orders;
        DEALLOCATE new_orders;
        """;

    private const string OneUpdate = "UPDATE dbo.Orders\nSET Status = 'Ready'\nWHERE Status = 'New';";
    private const string UndoUpdate = "UPDATE dbo.Orders SET Status = 'New' WHERE Status = 'Ready';";

    public static readonly Case[] All =
    [
        new("function-on-column",
            "SELECT OrderId, Total\nFROM dbo.Orders\nWHERE YEAR(OrderDate) = 2025 AND MONTH(OrderDate) = 3;"),
        new("optional-parameter", OptionalCustomer, Compatibility: 160, Setting: "SQL Server 2022 behaviour"),
        new("optional-parameter", OptionalCustomer, Setting: "SQL Server 2025 behaviour"),
        new("select-star",
            "SELECT *\nFROM dbo.Orders\nWHERE CustomerId = 4242;",
            "SELECT OrderId, OrderDate, Total\nFROM dbo.Orders\nWHERE CustomerId = 4242;"),
        new("row-by-row", Loop, OneUpdate, Undo: UndoUpdate, Setting: "each change saved on its own"),
        new("row-by-row", $"BEGIN TRANSACTION;\n{Loop}\nCOMMIT;", $"BEGIN TRANSACTION;\n{OneUpdate}\nCOMMIT;", Undo: UndoUpdate, Setting: "all in one transaction"),
        new("union-distinct",
            "SELECT OrderId, Total FROM dbo.Orders WHERE OrderDate < '20240101'\nUNION\nSELECT OrderId, Total FROM dbo.Orders WHERE OrderDate >= '20250101';",
            "SELECT OrderId, Total FROM dbo.Orders WHERE OrderDate < '20240101'\nUNION ALL\nSELECT OrderId, Total FROM dbo.Orders WHERE OrderDate >= '20250101';"),
        new("count-instead-of-exists",
            "SELECT c.CustomerId\nFROM dbo.Customers AS c\nWHERE (SELECT COUNT(*) FROM dbo.Orders AS o WHERE o.CustomerId = c.CustomerId) > 0;"),

        new("not-in-null",
            "SELECT c.CustomerId, c.Name\nFROM dbo.Customers AS c\nWHERE c.CustomerId NOT IN (SELECT o.CustomerId FROM dbo.Orders AS o);",
            SameRows: false),
        new("equals-null",
            "SELECT OrderId\nFROM dbo.Orders\nWHERE ShippedDate = NULL;",
            SameRows: false),
        new("between-dates",
            "SELECT OrderId, Total\nFROM dbo.Orders\nWHERE OrderDate BETWEEN '20250101' AND '20250131';",
            SameRows: false),
        new("outer-join-filtered",
            "SELECT c.CustomerId, o.OrderId\nFROM dbo.Customers AS c\nLEFT JOIN dbo.Orders AS o ON o.CustomerId = c.CustomerId\nWHERE o.Status = 'New';",
            "SELECT c.CustomerId, o.OrderId\nFROM dbo.Customers AS c\nLEFT JOIN dbo.Orders AS o\n    ON o.CustomerId = c.CustomerId AND o.Status = 'New';",
            SameRows: false),
    ];
}
