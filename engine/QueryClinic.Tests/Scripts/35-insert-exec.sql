INSERT INTO #r (a, b) EXEC dbo.GetThings @x = 1;
INSERT INTO dbo.T (a, b) VALUES (1, N'x'), (2, N'y');
