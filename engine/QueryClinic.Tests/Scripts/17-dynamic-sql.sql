DECLARE @sql nvarchar(max) = N'SELECT * FROM dbo.Users WHERE Name = ''' + @name + N'''';
EXEC (@sql);
EXEC sp_executesql N'SELECT * FROM dbo.Users WHERE Name = @n', N'@n nvarchar(50)', @n = @name;
