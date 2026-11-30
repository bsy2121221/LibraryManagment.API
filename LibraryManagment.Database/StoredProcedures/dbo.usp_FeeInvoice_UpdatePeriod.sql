/*
Admin edits a fee invoice's period (including paid fees). DueDate is set to PeriodEnd.
Unique (BookingId, PeriodStart) is enforced by the index.
Errors: 50404 not found, 50400 bad dates / cancelled
*/
CREATE PROCEDURE dbo.usp_FeeInvoice_UpdatePeriod
    @InvoiceId   INT,
    @PeriodStart DATE,
    @PeriodEnd   DATE
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now DATETIME2(0) = SYSUTCDATETIME();
    DECLARE @Status TINYINT, @BookingId INT;

    IF @PeriodEnd < @PeriodStart
        THROW 50400, N'The period end must be on or after the period start.', 1;
    IF @PeriodEnd > DATEADD(YEAR, 1, @PeriodStart)
        THROW 50400, N'A fee can cover at most one year.', 1;

    BEGIN TRANSACTION;

    SELECT @Status = Status, @BookingId = BookingId
    FROM dbo.FeeInvoices WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @InvoiceId;

    IF @Status IS NULL
        THROW 50404, N'Fee not found.', 1;
    IF @Status = 4
        THROW 50400, N'Cancelled fees cannot have their period edited.', 1;

    UPDATE dbo.FeeInvoices
    SET PeriodStart = @PeriodStart,
        PeriodEnd = @PeriodEnd,
        DueDate = @PeriodEnd,
        UpdatedAt = @Now
    WHERE Id = @InvoiceId;

    COMMIT TRANSACTION;

    SELECT *
    FROM dbo.vw_FeeInvoiceDetails
    WHERE Id = @InvoiceId;
END
