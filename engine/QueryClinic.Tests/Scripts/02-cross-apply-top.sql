SELECT c.CustomerId, x.OrderId FROM dbo.Customers AS c CROSS APPLY (SELECT TOP (3) o.OrderId FROM dbo.Orders AS o WHERE o.CustomerId = c.CustomerId ORDER BY o.OrderDate DESC) AS x;
