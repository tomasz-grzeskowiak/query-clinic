CREATE OR ALTER PROCEDURE dbo.SearchOrders @CustomerId int = NULL, @Status varchar(20) = NULL
AS
SELECT o.OrderId, o.OrderDate, o.Total
FROM dbo.Orders AS o
WHERE (@CustomerId IS NULL OR o.CustomerId = @CustomerId)
  AND (@Status IS NULL OR o.Status = @Status)
  AND o.Total <> NULL;
