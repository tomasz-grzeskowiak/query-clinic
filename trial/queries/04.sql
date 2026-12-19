CREATE OR ALTER PROCEDURE dbo.FindUser @name nvarchar(50)
AS
BEGIN
    DECLARE @sql nvarchar(max);
    SET @sql = N'SELECT UserId, Email FROM dbo.Users WHERE Name = ''' + @name + N'''';
    EXEC (@sql);
END;
