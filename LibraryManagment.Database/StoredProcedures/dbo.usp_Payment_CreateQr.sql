-- Records a Razorpay dynamic UPI QR code created for a held seat (@FeeInvoiceId NULL) or a monthly fee.
-- GatewayOrderId holds the qr_code_id, so usp_Booking_ConfirmPayment confirms QR payments exactly like checkout orders.
-- Returns the new Id.
CREATE PROCEDURE dbo.usp_Payment_CreateQr
    @UserId         INT,
    @BookingId      INT,
    @FeeInvoiceId   INT,
    @Gateway        VARCHAR(20),
    @GatewayOrderId VARCHAR(100),
    @Amount         DECIMAL(10,2),
    @Currency       CHAR(3),
    @QrImageUrl     NVARCHAR(500),
    @QrCloseBy      DATETIME2(0)
AS
BEGIN
    SET NOCOUNT ON;

    INSERT INTO dbo.Payments (UserId, BookingId, FeeInvoiceId, Gateway, GatewayOrderId, Amount, Currency, Status,
                              Method, QrImageUrl, QrCloseBy)
    OUTPUT INSERTED.Id
    VALUES (@UserId, @BookingId, @FeeInvoiceId, @Gateway, @GatewayOrderId, @Amount, @Currency, 1,
            'UpiQr', @QrImageUrl, @QrCloseBy);
END
