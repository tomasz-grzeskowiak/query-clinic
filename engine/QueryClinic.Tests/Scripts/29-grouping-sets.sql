SELECT Country, City, SUM(Total) AS Total FROM dbo.Sales GROUP BY GROUPING SETS ((Country, City), (Country), ());
