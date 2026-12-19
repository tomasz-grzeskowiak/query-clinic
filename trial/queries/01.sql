SELECT o.OrderId, o.CustomerId, o.Total
FROM dbo.Orders AS o
WHERE YEAR(o.OrderDate) = 2025 AND MONTH(o.OrderDate) = 3
ORDER BY 3 DESC;
