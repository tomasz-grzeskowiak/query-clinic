SELECT CustomerId FROM dbo.Customers WHERE dbo.fn_CleanPhone(Phone) = @p;
