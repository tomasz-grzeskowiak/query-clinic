UPDATE o SET o.Status = 'X' FROM dbo.Orders AS o JOIN dbo.Customers AS c ON c.CustomerId = o.CustomerId WHERE c.Country = N'DK';
