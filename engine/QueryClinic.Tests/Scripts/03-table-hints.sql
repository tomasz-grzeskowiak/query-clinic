SELECT o.OrderId FROM dbo.Orders AS o WITH (NOLOCK) INNER JOIN dbo.OrderLines AS l WITH (NOLOCK, INDEX(IX_Lines)) ON l.OrderId = o.OrderId;
