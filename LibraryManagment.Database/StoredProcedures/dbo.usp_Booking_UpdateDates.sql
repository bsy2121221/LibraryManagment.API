/*
Admin updates fee start (StartDate) and optional fee end (EndDate) on an Active booking.
If NextDueDate falls before the new StartDate, it is moved up to StartDate.
Past invoices are not rewritten.
Errors: 50404 not found, 50400 not active / bad dates
*/
CREATE PROCEDURE dbo.usp_Booking_UpdateDates
    @UserId    INT,
    @StartDate DATE,
    @EndDate   DATE = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now DATETIME2(0) = SYSUTCDATETIME();
    DECLARE @BookingId INT, @Status TINYINT, @NextDueDate DATE;

    IF @EndDate IS NOT NULL AND @EndDate < @StartDate
        THROW 50400, N'The fee end date must be on or after the fee start date.', 1;

    BEGIN TRANSACTION;

    SELECT @BookingId = Id, @Status = Status, @NextDueDate = NextDueDate
    FROM dbo.Bookings WITH (UPDLOCK, HOLDLOCK)
    WHERE UserId = @UserId AND Status IN (1, 2);

    IF @BookingId IS NULL
        THROW 50404, N'This student has no seat.', 1;
    IF @Status <> 2
        THROW 50400, N'Fee dates can only be edited for an active seat booking.', 1;

    IF @NextDueDate IS NULL OR @NextDueDate < @StartDate
        SET @NextDueDate = @StartDate;

    UPDATE dbo.Bookings
    SET StartDate = @StartDate,
        EndDate = @EndDate,
        NextDueDate = @NextDueDate,
        UpdatedAt = @Now
    WHERE Id = @BookingId;

    COMMIT TRANSACTION;

    SELECT d.*
    FROM dbo.vw_BookingDetails d
    WHERE d.Id = @BookingId;
END
