/*
ONE-TIME upgrade of an existing database: Razorpay dynamic UPI QR code payments.
Adds Method / QrImageUrl / QrCloseBy / QrClosedAt to dbo.Payments (existing rows become Method = 'Checkout').
Run after 009, then run 01_CreateAllProcedures.sql (new QR procedures + updated usp_Payment_GetByOrderId).
Not needed for a new database (00_CreateAll.sql has everything).

SSMS: Query menu -> SQLCMD Mode, then Execute (F5).
Safe to run again.
*/

:on error exit

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'dbo.Payments', N'Method') IS NULL
BEGIN
    PRINT 'Adding dbo.Payments.Method...';
    ALTER TABLE dbo.Payments ADD Method VARCHAR(10) NOT NULL CONSTRAINT DF_Payments_Method DEFAULT ('Checkout');
END
GO

IF COL_LENGTH(N'dbo.Payments', N'QrImageUrl') IS NULL
BEGIN
    PRINT 'Adding dbo.Payments.QrImageUrl...';
    ALTER TABLE dbo.Payments ADD QrImageUrl NVARCHAR(500) NULL;
END
GO

IF COL_LENGTH(N'dbo.Payments', N'QrCloseBy') IS NULL
BEGIN
    PRINT 'Adding dbo.Payments.QrCloseBy...';
    ALTER TABLE dbo.Payments ADD QrCloseBy DATETIME2(0) NULL;
END
GO

IF COL_LENGTH(N'dbo.Payments', N'QrClosedAt') IS NULL
BEGIN
    PRINT 'Adding dbo.Payments.QrClosedAt...';
    ALTER TABLE dbo.Payments ADD QrClosedAt DATETIME2(0) NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_Payments_Method' AND parent_object_id = OBJECT_ID(N'dbo.Payments')
)
BEGIN
    PRINT 'Adding CK_Payments_Method...';
    ALTER TABLE dbo.Payments ADD CONSTRAINT CK_Payments_Method CHECK (Method IN ('Checkout', 'UpiQr'));
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Payments_OpenQr' AND object_id = OBJECT_ID(N'dbo.Payments'))
BEGIN
    PRINT 'Adding IX_Payments_OpenQr...';
    CREATE INDEX IX_Payments_OpenQr ON dbo.Payments (BookingId, FeeInvoiceId) WHERE Method = 'UpiQr' AND QrClosedAt IS NULL;
END
GO

PRINT 'Done. Now run 01_CreateAllProcedures.sql.';
GO
