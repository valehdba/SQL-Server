-- Run on SQL1 (the future primary). A database joins an AG only with FULL recovery and a full backup.
CREATE DATABASE SalesDB;
GO
ALTER DATABASE SalesDB SET RECOVERY FULL;
GO
CREATE TABLE SalesDB.dbo.orders (
    order_id   int IDENTITY PRIMARY KEY,
    customer   nvarchar(50) NOT NULL,
    amount     decimal(10,2) NOT NULL,
    created_at datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
);
INSERT INTO SalesDB.dbo.orders (customer, amount) VALUES (N'Aysel', 120), (N'Murad', 75.5), (N'Nigar', 310);
GO
BACKUP DATABASE SalesDB TO DISK = N'D:\SQLBackup\SalesDB.bak' WITH INIT, CHECKSUM;
