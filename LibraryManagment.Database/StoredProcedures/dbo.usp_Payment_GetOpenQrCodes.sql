/*
Unpaid QR codes that are still open for one target, newest first:
  @FeeInvoiceId NULL -> the seat booking QR codes of @BookingId
  @FeeInvoiceId set  -> the QR codes of that monthly fee
Used to reuse an existing QR code and to close leftovers once the target is paid.
*/
CREATE PROCEDURE dbo.usp_Payment_GetOpenQrCodes
    @BookingId    INT,
    @FeeInvoiceId INT
AS
BEGIN
    SET NOCOUNT ON;

    SELECT Id, UserId, BookingId, FeeInvoiceId, Gateway, GatewayOrderId, GatewayPaymentId, Amount, Currency,
           Status, FailureReason, CreatedAt, UpdatedAt, Method, QrImageUrl, QrCloseBy, QrClosedAt
    FROM dbo.Payments
    WHERE Method = 'UpiQr'
      AND QrClosedAt IS NULL
      AND Status = 1
      AND (   (@FeeInvoiceId IS NULL AND BookingId = @BookingId AND FeeInvoiceId IS NULL)
           OR (@FeeInvoiceId IS NOT NULL AND FeeInvoiceId = @FeeInvoiceId))
    ORDER BY CreatedAt DESC, Id DESC;
END
