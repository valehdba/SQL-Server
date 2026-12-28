-- Integration test source: covers edge cases of types, keys and identifiers.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
GO
IF DB_ID(N'sql2pg_it') IS NULL CREATE DATABASE sql2pg_it;
GO
ALTER DATABASE sql2pg_it SET ALLOW_SNAPSHOT_ISOLATION ON;
GO
USE sql2pg_it;
GO
CREATE SCHEMA sales;
GO
CREATE TYPE dbo.PhoneNumber FROM nvarchar(20);
GO
CREATE TABLE dbo.Customers (
    CustomerId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Customers PRIMARY KEY,
    Email nvarchar(200) NOT NULL CONSTRAINT UQ_Customers_Email UNIQUE,
    FullName nvarchar(100) NULL,
    Phone dbo.PhoneNumber NULL,
    IsActive bit NOT NULL DEFAULT (1),
    CreatedAt datetime2(7) NOT NULL DEFAULT (sysdatetime()),
    RowGuid uniqueidentifier NOT NULL DEFAULT (newid())
);
CREATE TABLE sales.Orders (
    OrderId bigint IDENTITY(1000,5) NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
    CustomerId int NOT NULL CONSTRAINT FK_Orders_Customers REFERENCES dbo.Customers(CustomerId) ON DELETE CASCADE,
    ParentOrderId bigint NULL CONSTRAINT FK_Orders_Parent REFERENCES sales.Orders(OrderId),
    Amount money NOT NULL CONSTRAINT CK_Orders_Amount CHECK (Amount >= 0),
    Note varchar(max) NULL,
    Total AS (Amount * 2)
);
CREATE INDEX IX_Orders_Customer ON sales.Orders (CustomerId DESC) INCLUDE (Amount) WHERE Amount > 0;
CREATE TABLE dbo.AllTypes (
    Id int NOT NULL PRIMARY KEY,
    c_tiny tinyint, c_small smallint, c_big bigint,
    c_dec decimal(38,10), c_money money, c_smallmoney smallmoney,
    c_float float, c_real real,
    c_date date, c_dt datetime, c_dt2 datetime2(7), c_sdt smalldatetime, c_dto datetimeoffset(7), c_time time(7),
    c_char char(5), c_nchar nchar(5), c_varchar varchar(50), c_nvarchar nvarchar(max), c_ntext ntext,
    c_bin binary(4), c_varbin varbinary(max), c_image image, c_rv rowversion,
    c_uuid uniqueidentifier, c_xml xml, c_variant sql_variant, c_hier hierarchyid, c_geo geography
);
CREATE TABLE dbo.EmptyIdentity (Id int IDENTITY(10,10) NOT NULL PRIMARY KEY, V int NULL);
CREATE TABLE dbo.Down (Id int IDENTITY(-1,-1) NOT NULL PRIMARY KEY, V int NULL);
CREATE TABLE dbo.[Weird "Name" Table] ([select] int NOT NULL, [Order]]By] nvarchar(10) NULL, [Ünvan] nvarchar(10) NULL);
GO
INSERT dbo.Customers (Email, FullName, Phone, IsActive) VALUES
    (N'a@x.az', N'Əli Vəliyev 🚀', N'+994', 1), (N'b@x.az', NULL, NULL, 0), (N'c@x.az', N'', NULL, 1);
INSERT sales.Orders (CustomerId, ParentOrderId, Amount, Note) VALUES (1, NULL, 400000000000000.5807, 'x'), (2, 1000, 0, NULL);
DELETE dbo.Customers WHERE CustomerId = 3;   -- identity last_value (3) is above max(id)
INSERT dbo.AllTypes (Id, c_tiny, c_small, c_big, c_dec, c_money, c_smallmoney, c_float, c_real, c_date, c_dt, c_dt2, c_sdt,
    c_dto, c_time, c_char, c_nchar, c_varchar, c_nvarchar, c_ntext, c_bin, c_varbin, c_image, c_uuid, c_xml, c_variant, c_hier, c_geo)
VALUES (1, 255, -32768, -9223372036854775808, 1234567890123456789012345678.0123456789, -922337203685477.5808, 214748.3647,
    1.7976931348623157E308, 3.40E38, '0001-01-01', '9999-12-31T23:59:59.997', '9999-12-31T23:59:59.9999999', '2079-06-06T23:59:00',
    '2024-03-05T10:20:30.1234567+04:00', '23:59:59.9999999', 'ab', N'ə', 'tab' + CHAR(9) + 'nl' + CHAR(10) + 'cr' + CHAR(13) + 'bs\ \N \.',
    REPLICATE(CONVERT(nvarchar(max), N'ə🚀'), 100000), N'ntext', 0x00FF, CONVERT(varbinary(max), REPLICATE(CONVERT(varchar(max), 'A'), 100000)),
    0x, '6F9619FF-8B86-D011-B42D-00C04FC964FF', '<a b="1">t</a>', CONVERT(int, 42), '/1/2/', geography::Point(40.4, 49.8, 4326));
INSERT dbo.AllTypes (Id) VALUES (2);
INSERT dbo.Down (V) VALUES (1), (2);
INSERT dbo.[Weird "Name" Table] VALUES (1, N'\N', N'');
GO
