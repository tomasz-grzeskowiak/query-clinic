SELECT p.ProductId, p.Name
FROM dbo.Products AS p
WHERE p.ProductId NOT IN (SELECT l.ProductId FROM dbo.OrderLines AS l)
  AND UPPER(p.Category) = 'TOYS';
