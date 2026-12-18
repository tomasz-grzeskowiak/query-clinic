export interface Sample {
  name: string
  sql: string
}

export const samples: Sample[] = [
  {
    name: 'Orders report',
    sql: `-- Open orders from March, by customer
SELECT c.Name, o.*
FROM dbo.Customers AS c WITH (NOLOCK)
LEFT JOIN dbo.Orders AS o WITH (NOLOCK)
    ON o.CustomerId = c.CustomerId
WHERE YEAR(o.OrderDate) = 2025
  AND MONTH(o.OrderDate) = 3
  AND o.Status = 'Open'
  AND o.ShippedDate = NULL
ORDER BY 1;
`,
  },
  {
    name: 'Customers who never ordered',
    sql: `SELECT c.CustomerId, c.Name, c.Email
FROM dbo.Customers AS c
WHERE c.CustomerId NOT IN (SELECT o.CustomerId FROM dbo.Orders AS o)
  AND UPPER(c.Country) = 'DENMARK'
  AND c.Created BETWEEN '2025-01-01' AND '2025-01-31';
`,
  },
  {
    name: 'Search procedure',
    sql: `CREATE OR ALTER PROCEDURE dbo.SearchCustomers
    @name nvarchar(100) = NULL,
    @country nvarchar(50) = NULL
AS
BEGIN
    IF @name IS NOT NULL
    BEGIN
        DECLARE @sql nvarchar(max) =
            N'SELECT CustomerId, Name FROM dbo.Customers WHERE Name LIKE ''%' + @name + N'%''';
        EXEC (@sql);
        RETURN;
    END;

    SELECT TOP (100) CustomerId, Name
    FROM dbo.Customers
    WHERE (@country IS NULL OR Country = @country);
END;
`,
  },
  {
    name: 'Nightly clean-up',
    sql: `DECLARE @id int;

DECLARE old_orders CURSOR FOR
    SELECT OrderId FROM dbo.Orders WHERE DATEDIFF(DAY, OrderDate, GETDATE()) > 365;

OPEN old_orders;
FETCH NEXT FROM old_orders INTO @id;

WHILE @@FETCH_STATUS = 0
BEGIN
    INSERT INTO dbo.OrderArchive (OrderId, ArchivedAt) VALUES (@id, SYSDATETIME());
    DELETE FROM dbo.OrderLines WHERE OrderId = @id;
    FETCH NEXT FROM old_orders INTO @id;
END;

CLOSE old_orders;
DEALLOCATE old_orders;

DELETE FROM dbo.OrderStaging;
`,
  },
  {
    name: 'A healthy query',
    sql: `SELECT c.CustomerId, c.Name, SUM(o.Total) AS Spent
FROM dbo.Customers AS c
INNER JOIN dbo.Orders AS o
    ON o.CustomerId = c.CustomerId
WHERE o.OrderDate >= '20250101'
  AND o.OrderDate < '20260101'
GROUP BY c.CustomerId, c.Name
HAVING SUM(o.Total) > 10000
ORDER BY Spent DESC, c.CustomerId;
`,
  },
]
