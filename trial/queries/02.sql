SELECT c.Name, COUNT(o.OrderId) AS OpenOrders
FROM dbo.Customers AS c
LEFT JOIN dbo.Orders AS o ON o.CustomerId = c.CustomerId
WHERE o.Status = 'Open' AND c.Country = 'DK'
GROUP BY c.Name;
