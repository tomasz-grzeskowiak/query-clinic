SELECT o.OrderId, o.Total
FROM dbo.Orders AS o
WHERE CONVERT(varchar(7), o.OrderDate, 120) = '2025-03' AND o.Total * 1.25 > 1000;
