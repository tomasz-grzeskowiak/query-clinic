SELECT c.CustomerId, x.OrderId FROM dbo.Customers AS c OUTER APPLY dbo.GetLastOrder(c.CustomerId) AS x;
