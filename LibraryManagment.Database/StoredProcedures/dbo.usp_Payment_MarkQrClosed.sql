-- The QR code is closed at Razorpay (or expired). An unpaid one becomes Failed with @Reason;
-- a paid one keeps its status. A payment that still arrives later is confirmed by usp_Booking_ConfirmPayment as usual.
CREATE PROCEDURE dbo.usp_Payment_MarkQrClosed
    @GatewayOrderId VARCHAR(100),
    @Reason         NVARCHAR(500)
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @Now DATETIME2(0) = SYSUTCDATETIME();

    UPDATE dbo.Payments
    SET QrClosedAt = @Now,
        Status = CASE WHEN Status = 1 THEN 3 ELSE Status END,
        FailureReason = CASE WHEN Status = 1 THEN @Reason ELSE FailureReason END,
        UpdatedAt = @Now
    WHERE GatewayOrderId = @GatewayOrderId AND Method = 'UpiQr' AND QrClosedAt IS NULL;
END
