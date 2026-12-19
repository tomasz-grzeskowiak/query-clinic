SELECT TOP (10) o.OrderId, o.OrderDate, o.Total
FROM dbo.Orders AS o WITH (NOLOCK)
WHERE o.Status = 'Open';
