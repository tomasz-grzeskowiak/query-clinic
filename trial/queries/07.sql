SELECT c.Name, o.OrderId, o.OrderDate
FROM dbo.Customers c, dbo.Orders o
WHERE c.CustomerId = o.CustomerId
  AND o.OrderDate BETWEEN '2025-01-01' AND '2025-01-31';
