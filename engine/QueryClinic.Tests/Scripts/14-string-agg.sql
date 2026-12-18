SELECT CustomerId, STRING_AGG(CAST(OrderId AS varchar(max)), ',') WITHIN GROUP (ORDER BY OrderDate) AS Ids FROM dbo.Orders GROUP BY CustomerId;
