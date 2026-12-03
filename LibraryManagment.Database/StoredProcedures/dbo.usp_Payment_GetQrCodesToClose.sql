/*
Run by the API's background job. Unpaid QR codes that are still open but no longer usable:
  - close_by has passed (Razorpay has closed it already; only our record needs updating)
  - seat QR: the hold ended (booking no longer Held, or hold time ran out)
  - fee QR: the fee is no longer Due/Overdue (paid another way or cancelled)
*/
CREATE PROCEDURE dbo.usp_Payment_GetQrCodesToClose
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @Now DATETIME2(0) = SYSUTCDATETIME();

    SELECT TOP (100)
           p.Id, p.UserId, p.BookingId, p.FeeInvoiceId, p.Gateway, p.GatewayOrderId, p.GatewayPaymentId, p.Amount,
           p.Currency, p.Status, p.FailureReason, p.CreatedAt, p.UpdatedAt, p.Method, p.QrImageUrl, p.QrCloseBy,
           p.QrClosedAt
    FROM dbo.Payments p
    LEFT JOIN dbo.Bookings b ON b.Id = p.BookingId
    LEFT JOIN dbo.FeeInvoices f ON f.Id = p.FeeInvoiceId
    WHERE p.Method = 'UpiQr'
      AND p.QrClosedAt IS NULL
      AND p.Status = 1
      AND (   p.QrCloseBy <= @Now
           OR (p.FeeInvoiceId IS NULL AND (b.Status <> 1 OR b.HoldExpiresAt <= @Now))
           OR (p.FeeInvoiceId IS NOT NULL AND f.Status NOT IN (1, 3)))
    ORDER BY p.Id;
END
