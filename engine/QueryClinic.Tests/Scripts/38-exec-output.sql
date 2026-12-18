DECLARE @total money; EXEC dbo.GetTotal @CustomerId = 5, @Total = @total OUTPUT; SELECT @total AS Total;
