CREATE OR ALTER PROCEDURE dbo.SearchOrders @CustomerId int = NULL, @From date = NULL AS
BEGIN
  SET NOCOUNT ON;
  SELECT o.OrderId, o.OrderDate FROM dbo.Orders AS o
  WHERE (@CustomerId IS NULL OR o.CustomerId = @CustomerId) AND (@From IS NULL OR o.OrderDate >= @From);
END;
