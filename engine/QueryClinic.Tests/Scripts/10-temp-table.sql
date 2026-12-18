SELECT o.CustomerId, SUM(o.Total) AS Total INTO #t FROM dbo.Orders AS o GROUP BY o.CustomerId;
CREATE CLUSTERED INDEX cx ON #t (CustomerId);
SELECT * FROM #t;
