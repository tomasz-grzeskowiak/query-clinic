-- A made-up shop, the same on every run: 50,000 customers and 2,000,000 orders from 2023 to 2025.
CREATE TABLE dbo.Customers
(
    CustomerId int NOT NULL CONSTRAINT PK_Customers PRIMARY KEY,
    Name nvarchar(60) NOT NULL,
    Country varchar(20) NOT NULL
);

CREATE TABLE dbo.Orders
(
    OrderId int NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
    CustomerId int NULL, -- NULL is an order without an account
    OrderDate datetime2(0) NOT NULL,
    ShippedDate datetime2(0) NULL,
    Status varchar(10) NOT NULL,
    Total decimal(10, 2) NOT NULL,
    Note char(100) NOT NULL
);

INSERT INTO dbo.Customers (CustomerId, Name, Country)
SELECT value, CONCAT(N'Customer ', value), CHOOSE(value % 4 + 1, 'Denmark', 'Poland', 'Germany', 'Sweden')
FROM GENERATE_SERIES(1, 50000);

-- Customers 1 to 45,000 order, the last 5,000 never do. Every 1,000th order has no account.
INSERT INTO dbo.Orders WITH (TABLOCK) (OrderId, CustomerId, OrderDate, ShippedDate, Status, Total, Note)
SELECT n.value,
       IIF(n.value % 1000 = 0, NULL, CAST(n.value * CAST(7919 AS bigint) % 45000 AS int) + 1),
       d.OrderDate,
       IIF(n.value % 100 = 1, NULL, DATEADD(DAY, 2, d.OrderDate)),
       CASE n.value % 100 WHEN 1 THEN 'New' WHEN 2 THEN 'Returned' ELSE 'Shipped' END,
       n.value * CAST(104729 AS bigint) % 100000 / 100.0 + 1,
       'A note of a fixed length, so that a row is about as wide as in a real table.'
FROM GENERATE_SERIES(1, 2000000) AS n
CROSS APPLY (SELECT DATEADD(SECOND, CAST(n.value * CAST(15485863 AS bigint) % 94694400 AS int), CAST('20230101' AS datetime2(0)))) AS d (OrderDate);

CREATE INDEX IX_Orders_OrderDate ON dbo.Orders (OrderDate) INCLUDE (Total);
CREATE INDEX IX_Orders_CustomerId ON dbo.Orders (CustomerId) INCLUDE (OrderDate, Total);
CREATE INDEX IX_Orders_Status ON dbo.Orders (Status) INCLUDE (CustomerId);
CREATE INDEX IX_Orders_ShippedDate ON dbo.Orders (ShippedDate);

UPDATE STATISTICS dbo.Customers WITH FULLSCAN;
UPDATE STATISTICS dbo.Orders WITH FULLSCAN;
