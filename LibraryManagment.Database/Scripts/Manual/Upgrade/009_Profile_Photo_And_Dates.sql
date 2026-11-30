/*
ONE-TIME upgrade of an existing database: student profile photo, booking fee end date,
editable join/fee dates, and DueDate = PeriodEnd (calendar-month aware).
Run after 008. Not needed for a new database (00_CreateAll.sql has everything).

SSMS: Query menu -> SQLCMD Mode, check DbProjectPath below, then Execute (F5).
Safe to run again.
*/

:setvar DbProjectPath "C:\Users\bakumar\Documents\Project\LibraryManagment\LibraryManagment_API\LibraryManagment.Database"
:on error exit

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'dbo.Users', N'PhotoUrl') IS NULL
BEGIN
    PRINT 'Adding dbo.Users.PhotoUrl...';
    ALTER TABLE dbo.Users ADD PhotoUrl NVARCHAR(500) NULL;
END
GO

IF COL_LENGTH(N'dbo.Bookings', N'EndDate') IS NULL
BEGIN
    PRINT 'Adding dbo.Bookings.EndDate...';
    ALTER TABLE dbo.Bookings ADD EndDate DATE NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_Bookings_Dates' AND parent_object_id = OBJECT_ID(N'dbo.Bookings')
)
BEGIN
    PRINT 'Adding CK_Bookings_Dates...';
    ALTER TABLE dbo.Bookings ADD CONSTRAINT CK_Bookings_Dates
        CHECK (EndDate IS NULL OR StartDate IS NULL OR EndDate >= StartDate);
END
GO

PRINT 'Backfilling unpaid fee DueDate to PeriodEnd where Due was period start...';
UPDATE dbo.FeeInvoices
SET DueDate = PeriodEnd,
    UpdatedAt = SYSUTCDATETIME()
WHERE Status IN (1, 3)
  AND DueDate = PeriodStart
  AND PeriodEnd <> PeriodStart;
GO

PRINT 'Creating views...';
:r $(DbProjectPath)\Scripts\Manual\02_CreateAllViews.sql
GO

PRINT 'Creating stored procedures...';
:r $(DbProjectPath)\Scripts\Manual\01_CreateAllProcedures.sql
GO

PRINT 'Profile photo and fee dates upgrade done.';
