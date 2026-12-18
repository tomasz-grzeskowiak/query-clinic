SELECT c.CustomerId FROM dbo.Customers AS c WHERE c.CustomerId NOT IN (SELECT o.CustomerId FROM dbo.Orders AS o);
