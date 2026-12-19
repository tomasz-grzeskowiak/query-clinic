SELECT OrderId, CustomerId, Total
FROM dbo.Orders
WHERE DATEDIFF(DAY, OrderDate, GETDATE()) < 30 AND Status = 'Open';
