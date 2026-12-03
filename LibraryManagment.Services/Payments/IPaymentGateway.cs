namespace LibraryManagement.Services.Payments
{
    // One implementation per payment provider. The active one is chosen by "Payment:Provider" in appsettings.json.
    public interface IPaymentGateway
    {
        // Stored in dbo.Payments.Gateway and sent to the UI ("Mock" / "Razorpay")
        string Name { get; }

        // Public key the browser checkout needs (Razorpay KeyId). Never the secret.
        string PublicKey { get; }

        Task<GatewayOrder> CreateOrderAsync(long amountInPaise, string currency, string receipt,
            IDictionary<string, string> notes, CancellationToken cancellationToken = default);

        // Checks the signature the checkout returns after a successful payment
        bool VerifyPaymentSignature(string orderId, string paymentId, string signature);

        // Checks the signature header of a server-to-server webhook call
        bool VerifyWebhookSignature(string payload, string signature);

        // ---- Dynamic single-use UPI QR codes (fixed amount), offered next to the checkout ----

        Task<GatewayQrCode> CreateUpiQrCodeAsync(long amountInPaise, string name, string description, DateTime closeByUtc,
            IDictionary<string, string> notes, CancellationToken cancellationToken = default);

        // Id of a captured payment made on this QR code, or null when it has not been paid (or could not be checked)
        Task<string?> GetCapturedQrPaymentIdAsync(string qrCodeId, CancellationToken cancellationToken = default);

        // true = closed now or was already closed; false = could not close right now (try again later)
        Task<bool> CloseUpiQrCodeAsync(string qrCodeId, CancellationToken cancellationToken = default);
    }

    public record GatewayOrder(string OrderId, long AmountInPaise, string Currency);

    public record GatewayQrCode(string QrCodeId, string? ImageUrl, long AmountInPaise, DateTime CloseByUtc);
}
