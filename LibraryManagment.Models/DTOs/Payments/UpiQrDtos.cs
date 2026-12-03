using LibraryManagement.Models.DTOs.Bookings;
using LibraryManagement.Models.Enums;

namespace LibraryManagement.Models.DTOs.Payments
{
    // A dynamic single-use UPI QR code for one exact amount. The student scans it with any UPI app.
    public class UpiQrCodeDto
    {
        // "Mock" or "Razorpay": for Mock the UI shows a placeholder and a "simulate payment" button
        public string Provider { get; set; } = string.Empty;
        public string QrCodeId { get; set; } = string.Empty;

        // Razorpay-hosted QR image; null for Mock
        public string? ImageUrl { get; set; }

        public long AmountInPaise { get; set; }
        public decimal Amount { get; set; }
        public string Currency { get; set; } = "INR";
        public string Description { get; set; } = string.Empty;

        // When the QR code stops accepting payments, and seconds left measured on the server
        public DateTime CloseBy { get; set; }
        public int SecondsRemaining { get; set; }
    }

    public enum QrPaymentState : byte
    {
        // Waiting for the student to scan and pay
        Pending = 1,

        // Payment received and applied (or received but needs a refund: see Outcome)
        Paid = 2,

        // Expired or closed without payment
        Closed = 3
    }

    // Polled by the UI every few seconds while a QR code is on screen
    public class QrPaymentStatusDto
    {
        public string QrCodeId { get; set; } = string.Empty;
        public QrPaymentState State { get; set; }

        // Set when State = Paid
        public PaymentOutcome? Outcome { get; set; }
        public string Message { get; set; } = string.Empty;
        public BookingDto? Booking { get; set; }
    }

    // GET /api/bookings/{id}/status: lightweight check used while the booking QR code is shown
    public class BookingPaymentStatusDto
    {
        public int BookingId { get; set; }
        public BookingStatus Status { get; set; }
        public bool IsPaid { get; set; }
        public int? HoldSecondsRemaining { get; set; }

        // Set when a QR payment arrived but could not be applied (refund case)
        public string? Problem { get; set; }
    }
}
