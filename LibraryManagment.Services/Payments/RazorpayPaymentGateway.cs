using LibraryManagement.Models.Exceptions;
using LibraryManagement.Models.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace LibraryManagement.Services.Payments
{
    // Razorpay Orders API + signature checks. https://razorpay.com/docs/payments/server-integration/
    // Turn it on with "Payment": { "Provider": "Razorpay", "Razorpay": { KeyId, KeySecret, WebhookSecret } }.
    // Credentials may also come from RAZORPAY_KEY_ID / RAZORPAY_KEY_SECRET (.env).
    // UPI is offered by Razorpay Checkout automatically when it is enabled on the Razorpay account.
    public class RazorpayPaymentGateway : IPaymentGateway
    {
        public const string BaseUrl = "https://api.razorpay.com/v1/";
        public const long MinimumAmountInPaise = 100;

        private readonly HttpClient _httpClient;
        private readonly RazorpayOptions _options;
        private readonly ILogger<RazorpayPaymentGateway> _logger;

        public RazorpayPaymentGateway(HttpClient httpClient, IOptions<PaymentOptions> options, ILogger<RazorpayPaymentGateway> logger)
        {
            _options = options.Value.Razorpay;
            _logger = logger;
            _httpClient = httpClient;
            _httpClient.BaseAddress ??= new Uri(BaseUrl);
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"{_options.KeyId}:{_options.KeySecret}")));
        }

        public string Name => "Razorpay";

        public string PublicKey => _options.KeyId;

        public async Task<GatewayOrder> CreateOrderAsync(long amountInPaise, string currency, string receipt,
            IDictionary<string, string> notes, CancellationToken cancellationToken = default)
        {
            if (amountInPaise < MinimumAmountInPaise)
            {
                throw new BadRequestException($"Payment amount must be at least {MinimumAmountInPaise} paise.");
            }

            var request = new RazorpayOrderRequest(amountInPaise, currency, receipt, notes);
            using var response = await _httpClient.PostAsJsonAsync("orders", request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogError("Razorpay order creation failed with {StatusCode}: {Body}", (int)response.StatusCode, body);

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    throw new UnauthorizedException("Razorpay authentication failed. Check RAZORPAY_KEY_ID / RAZORPAY_KEY_SECRET.");
                }

                throw new InvalidOperationException($"Razorpay order creation failed ({(int)response.StatusCode}).");
            }

            var order = await response.Content.ReadFromJsonAsync<RazorpayOrderResponse>(cancellationToken)
                ?? throw new InvalidOperationException("Razorpay returned an empty order.");
            return new GatewayOrder(order.Id, order.Amount, order.Currency);
        }

        // https://razorpay.com/docs/api/qr-codes/create/
        public async Task<GatewayQrCode> CreateUpiQrCodeAsync(long amountInPaise, string name, string description, DateTime closeByUtc,
            IDictionary<string, string> notes, CancellationToken cancellationToken = default)
        {
            if (amountInPaise < MinimumAmountInPaise)
            {
                throw new BadRequestException($"Payment amount must be at least {MinimumAmountInPaise} paise.");
            }

            var request = new RazorpayQrRequest(
                Type: "upi_qr",
                Name: Truncate(name, 50),
                Usage: "single_use",
                FixedAmount: true,
                PaymentAmount: amountInPaise,
                Description: Truncate(description, 250),
                CloseBy: new DateTimeOffset(DateTime.SpecifyKind(closeByUtc, DateTimeKind.Utc)).ToUnixTimeSeconds(),
                Notes: notes);
            using var response = await _httpClient.PostAsJsonAsync("payments/qr_codes", request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogError("Razorpay QR code creation failed with {StatusCode}: {Body}", (int)response.StatusCode, body);

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    throw new UnauthorizedException("Razorpay authentication failed. Check RAZORPAY_KEY_ID / RAZORPAY_KEY_SECRET.");
                }

                throw new InvalidOperationException($"Razorpay QR code creation failed ({(int)response.StatusCode}).");
            }

            var qr = await response.Content.ReadFromJsonAsync<RazorpayQrResponse>(cancellationToken)
                ?? throw new InvalidOperationException("Razorpay returned an empty QR code.");
            var closeBy = qr.CloseBy is > 0 ? DateTimeOffset.FromUnixTimeSeconds(qr.CloseBy.Value).UtcDateTime : closeByUtc;
            return new GatewayQrCode(qr.Id, qr.ImageUrl, qr.PaymentAmount ?? amountInPaise, closeBy);
        }

        // https://razorpay.com/docs/api/qr-codes/fetch-payments/
        public async Task<string?> GetCapturedQrPaymentIdAsync(string qrCodeId, CancellationToken cancellationToken = default)
        {
            using var response = await _httpClient.GetAsync($"payments/qr_codes/{Uri.EscapeDataString(qrCodeId)}/payments", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning("Razorpay QR payments fetch for {QrCodeId} failed with {StatusCode}: {Body}",
                    qrCodeId, (int)response.StatusCode, body);
                return null;
            }

            var payments = await response.Content.ReadFromJsonAsync<RazorpayCollection<RazorpayPaymentItem>>(cancellationToken);
            return payments?.Items?.FirstOrDefault(p => p.Status == "captured")?.Id;
        }

        // https://razorpay.com/docs/api/qr-codes/close/
        public async Task<bool> CloseUpiQrCodeAsync(string qrCodeId, CancellationToken cancellationToken = default)
        {
            using var response = await _httpClient.PostAsync($"payments/qr_codes/{Uri.EscapeDataString(qrCodeId)}/close", null, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            // 400 = already closed (paid, expired or closed earlier): nothing left to do
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                _logger.LogInformation("Razorpay QR code {QrCodeId} was already closed: {Body}", qrCodeId, body);
                return true;
            }

            _logger.LogWarning("Razorpay QR code {QrCodeId} close failed with {StatusCode}: {Body}", qrCodeId, (int)response.StatusCode, body);
            return false;
        }

        private static string Truncate(string value, int maxLength)
            => value.Length <= maxLength ? value : value[..maxLength];

        // signature = HMAC_SHA256(order_id + "|" + payment_id, key_secret) as hex
        public bool VerifyPaymentSignature(string orderId, string paymentId, string signature)
            => SignatureMatches($"{orderId}|{paymentId}", _options.KeySecret, signature);

        // X-Razorpay-Signature = HMAC_SHA256(raw request body, webhook_secret) as hex
        public bool VerifyWebhookSignature(string payload, string signature)
            => !string.IsNullOrEmpty(_options.WebhookSecret) && SignatureMatches(payload, _options.WebhookSecret, signature);

        private static bool SignatureMatches(string payload, string secret, string signature)
        {
            if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(secret))
            {
                return false;
            }

            var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload));
            byte[] actual;
            try
            {
                actual = Convert.FromHexString(signature);
            }
            catch (FormatException)
            {
                return false;
            }
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }

        private sealed record RazorpayOrderRequest(
            [property: JsonPropertyName("amount")] long Amount,
            [property: JsonPropertyName("currency")] string Currency,
            [property: JsonPropertyName("receipt")] string Receipt,
            [property: JsonPropertyName("notes")] IDictionary<string, string> Notes);

        private sealed record RazorpayOrderResponse(
            [property: JsonPropertyName("id")] string Id,
            [property: JsonPropertyName("amount")] long Amount,
            [property: JsonPropertyName("currency")] string Currency);

        private sealed record RazorpayQrRequest(
            [property: JsonPropertyName("type")] string Type,
            [property: JsonPropertyName("name")] string Name,
            [property: JsonPropertyName("usage")] string Usage,
            [property: JsonPropertyName("fixed_amount")] bool FixedAmount,
            [property: JsonPropertyName("payment_amount")] long PaymentAmount,
            [property: JsonPropertyName("description")] string Description,
            [property: JsonPropertyName("close_by")] long CloseBy,
            [property: JsonPropertyName("notes")] IDictionary<string, string> Notes);

        private sealed record RazorpayQrResponse(
            [property: JsonPropertyName("id")] string Id,
            [property: JsonPropertyName("image_url")] string? ImageUrl,
            [property: JsonPropertyName("payment_amount")] long? PaymentAmount,
            [property: JsonPropertyName("close_by")] long? CloseBy);

        private sealed record RazorpayCollection<T>(
            [property: JsonPropertyName("items")] List<T>? Items);

        private sealed record RazorpayPaymentItem(
            [property: JsonPropertyName("id")] string Id,
            [property: JsonPropertyName("status")] string? Status);
    }
}
