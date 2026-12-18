SELECT CustomerId, [2024], [2025] FROM (SELECT CustomerId, YEAR(OrderDate) AS y, Total FROM dbo.Orders) AS s PIVOT (SUM(Total) FOR y IN ([2024], [2025])) AS p;
