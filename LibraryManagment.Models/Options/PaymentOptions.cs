namespace LibraryManagement.Models.Options
{
    public class PaymentOptions
    {
        public const string SectionName = "Payment";

        // "Mock" | "Razorpay"
        public string Provider { get; set; } = "Mock";
        public string Currency { get; set; } = "INR";

        // How long a monthly-fee UPI QR code stays open. Seat booking QR codes close when the seat hold ends.
        public int QrCodeMinutes { get; set; } = 15;
        public RazorpayOptions Razorpay { get; set; } = new();
    }

    public class RazorpayOptions
    {
        public string KeyId { get; set; } = string.Empty;
        public string KeySecret { get; set; } = string.Empty;
        public string WebhookSecret { get; set; } = string.Empty;
    }
}
