using LibraryManagement.Models.DTOs.Payments;
using LibraryManagement.Models.Entities;
using LibraryManagement.Models.Enums;

namespace LibraryManagement.Services.IServices
{
    // Razorpay dynamic single-use UPI QR codes, offered next to the existing "Pay with UPI" checkout.
    // A QR code is stored as a dbo.Payments row (Method = UpiQr, GatewayOrderId = qr_code_id), so it is confirmed by
    // the same usp_Booking_ConfirmPayment as checkout orders (idempotent, seat-lost / refund handling, notifications).
    public interface IUpiQrPaymentService
    {
        // QR code for the first month's fee of a held seat; closes when the seat hold ends
        Task<UpiQrCodeDto> CreateBookingQrAsync(int userId, int bookingId, CancellationToken cancellationToken = default);

        // QR code for a monthly fee that is due or overdue; open for Payment:QrCodeMinutes
        Task<UpiQrCodeDto> CreateFeeQrAsync(int userId, int invoiceId, CancellationToken cancellationToken = default);

        // Polled by the UI. Also asks Razorpay directly, so a payment is picked up even if the webhook is late or missing.
        Task<QrPaymentStatusDto> GetQrStatusAsync(int userId, string qrCodeId, CancellationToken cancellationToken = default);

        // Lightweight booking status for the checkout page (qrCodeId = the QR code on screen, optional)
        Task<BookingPaymentStatusDto> GetBookingStatusAsync(int userId, int bookingId, string? qrCodeId, CancellationToken cancellationToken = default);

        // Payment:Provider = Mock only: pretend the QR code was scanned and paid
        Task<QrPaymentStatusDto> MockPayAsync(int userId, string qrCodeId, CancellationToken cancellationToken = default);

        // Webhook qr_code.credited
        Task HandleQrCreditedAsync(string qrCodeId, string paymentId, string rawPayload, CancellationToken cancellationToken = default);

        // Webhook qr_code.closed without a payment
        Task HandleQrClosedAsync(string qrCodeId, string? closeReason, CancellationToken cancellationToken = default);

        // After any payment was confirmed: closes the leftover QR codes of the same seat booking / fee. Never throws.
        Task OnPaymentConfirmedAsync(Payment payment, PaymentOutcome outcome, CancellationToken cancellationToken = default);

        // Background job: closes QR codes whose hold ended, fee got paid/cancelled, or time ran out. Returns how many.
        Task<int> CloseStaleQrCodesAsync(CancellationToken cancellationToken = default);
    }
}
