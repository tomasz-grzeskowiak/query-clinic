SELECT IIF(TRY_CAST(Code AS int) IS NULL, 0, 1) AS IsNumber, CHOOSE(Level, 'a', 'b') AS L FROM dbo.Codes WHERE Code LIKE '%abc%';
