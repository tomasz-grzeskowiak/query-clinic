SELECT c.Name, o.OrderId FROM dbo.Customers c, dbo.Orders o WHERE c.CustomerId = o.CustomerId;
