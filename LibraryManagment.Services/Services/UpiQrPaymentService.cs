using LibraryManagement.DataAccess.IRepositories;
using LibraryManagement.Models.DTOs.Bookings;
using LibraryManagement.Models.DTOs.Payments;
using LibraryManagement.Models.Entities;
using LibraryManagement.Models.Enums;
using LibraryManagement.Models.Exceptions;
using LibraryManagement.Models.Options;
using LibraryManagement.Services.IServices;
using LibraryManagement.Services.Payments;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace LibraryManagement.Services.Services
{
    public class UpiQrPaymentService : IUpiQrPaymentService
    {
        // Razorpay rejects close_by less than 2 minutes ahead; keep a small safety margin
        private static readonly TimeSpan MinimumQrLifetime = TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(15);

        // An existing open QR code is reused only if it still has at least this long left
        private static readonly TimeSpan ReuseMargin = TimeSpan.FromSeconds(45);

        private readonly IPaymentGateway _gateway;
        private readonly IPaymentRepository _paymentRepository;
        private readonly IBookingRepository _bookingRepository;
        private readonly IFeeRepository _feeRepository;
        private readonly ISettingsService _settingsService;
        private readonly PaymentOptions _options;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<UpiQrPaymentService> _logger;

        public UpiQrPaymentService(
            IPaymentGateway gateway,
            IPaymentRepository paymentRepository,
            IBookingRepository bookingRepository,
            IFeeRepository feeRepository,
            ISettingsService settingsService,
            IOptions<PaymentOptions> options,
            TimeProvider timeProvider,
            ILogger<UpiQrPaymentService> logger)
        {
            _gateway = gateway;
            _paymentRepository = paymentRepository;
            _bookingRepository = bookingRepository;
            _feeRepository = feeRepository;
            _settingsService = settingsService;
            _options = options.Value;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

        // ------------------------------------------------------------------ create

        public async Task<UpiQrCodeDto> CreateBookingQrAsync(int userId, int bookingId, CancellationToken cancellationToken = default)
        {
            var booking = await _bookingRepository.GetByIdAsync(bookingId, cancellationToken);
            if (booking is null || booking.UserId != userId)
            {
                throw new NotFoundException("Booking not found.");
            }
            if (booking.Status == BookingStatus.Active)
            {
                throw new ConflictException("This seat is already booked and paid.");
            }
            if (!booking.IsHoldActive(UtcNow) || booking.HoldExpiresAt is not { } holdEnds)
            {
                throw new ConflictException("Your seat hold has ended. Please select the seat again.");
            }

            // The QR code closes when the hold ends, so nobody can pay for a seat that was already released
            var closeBy = AsUtc(holdEnds);
            if (closeBy - UtcNow < MinimumQrLifetime)
            {
                throw new ConflictException("Less than 2 minutes are left on your seat hold, so a QR code cannot be created. Please use Pay with UPI.");
            }

            var fee = await _settingsService.GetMonthlyFeeAsync(cancellationToken);
            var existing = await FindReusableAsync(booking.Id, null, fee, cancellationToken);
            if (existing is not null)
            {
                return ToDto(existing, DescribeBooking(booking));
            }

            var description = DescribeBooking(booking);
            var notes = new Dictionary<string, string>
            {
                ["booking_id"] = booking.Id.ToString(),
                ["seat_id"] = booking.SeatId.ToString(),
                ["student_id"] = userId.ToString(),
                ["purpose"] = "seat_booking",
                ["seat"] = $"{booking.SectionName} - {booking.SeatLabel}"
            };

            return await CreateAsync(userId, booking.Id, null, fee, description, closeBy, notes, cancellationToken);
        }

        public async Task<UpiQrCodeDto> CreateFeeQrAsync(int userId, int invoiceId, CancellationToken cancellationToken = default)
        {
            var invoice = await _feeRepository.GetByIdAsync(invoiceId, cancellationToken);
            if (invoice is null || invoice.UserId != userId)
            {
                throw new NotFoundException("Fee not found.");
            }
            if (invoice.Status is not (InvoiceStatus.Due or InvoiceStatus.Overdue))
            {
                throw new ConflictException("This fee is already paid or was cancelled.");
            }

            var existing = await FindReusableAsync(invoice.BookingId, invoice.Id, invoice.Amount, cancellationToken);
            var description = $"Seat {invoice.SeatLabel} - fee {invoice.PeriodStart:dd MMM} to {invoice.PeriodEnd:dd MMM yyyy}";
            if (existing is not null)
            {
                return ToDto(existing, description);
            }

            var booking = await _bookingRepository.GetByIdAsync(invoice.BookingId, cancellationToken)
                ?? throw new NotFoundException("Booking not found.");

            var minutes = Math.Max(3, _options.QrCodeMinutes);
            var closeBy = UtcNow.AddMinutes(minutes);
            var notes = new Dictionary<string, string>
            {
                ["booking_id"] = invoice.BookingId.ToString(),
                ["seat_id"] = booking.SeatId.ToString(),
                ["student_id"] = userId.ToString(),
                ["fee_invoice_id"] = invoice.Id.ToString(),
                ["purpose"] = "monthly_fee",
                ["seat"] = $"{invoice.SectionName} - {invoice.SeatLabel}"
            };

            return await CreateAsync(userId, invoice.BookingId, invoice.Id, invoice.Amount, description, closeBy, notes, cancellationToken);
        }

        private async Task<UpiQrCodeDto> CreateAsync(int userId, int bookingId, int? feeInvoiceId, decimal amount, string description,
            DateTime closeBy, IDictionary<string, string> notes, CancellationToken cancellationToken)
        {
            var libraryName = await _settingsService.GetLibraryNameAsync(cancellationToken);
            var amountInPaise = (long)Math.Round(amount * 100, MidpointRounding.AwayFromZero);

            var qr = await _gateway.CreateUpiQrCodeAsync(amountInPaise, libraryName, description, closeBy, notes, cancellationToken);

            var payment = new Payment
            {
                UserId = userId,
                BookingId = bookingId,
                FeeInvoiceId = feeInvoiceId,
                Gateway = _gateway.Name,
                GatewayOrderId = qr.QrCodeId,
                Amount = amount,
                Currency = _options.Currency,
                Method = PaymentMethods.UpiQr,
                QrImageUrl = qr.ImageUrl,
                QrCloseBy = qr.CloseByUtc
            };
            await _paymentRepository.CreateQrAsync(payment, cancellationToken);

            _logger.LogInformation("UPI QR code {QrCodeId} ({Gateway}) created for booking {BookingId} / fee {FeeInvoiceId}, amount {Amount}, closes {CloseBy:u}",
                qr.QrCodeId, _gateway.Name, bookingId, feeInvoiceId, amount, qr.CloseByUtc);

            return ToDto(payment, description);
        }

        // Same gateway, same amount and enough time left: show the same QR code again (e.g. after a page refresh)
        private async Task<Payment?> FindReusableAsync(int bookingId, int? feeInvoiceId, decimal amount, CancellationToken cancellationToken)
        {
            var open = await _paymentRepository.GetOpenQrCodesAsync(bookingId, feeInvoiceId, cancellationToken);
            return open.FirstOrDefault(p =>
                p.Gateway == _gateway.Name
                && p.Amount == amount
                && p.QrCloseBy is { } closeBy
                && AsUtc(closeBy) - UtcNow > ReuseMargin);
        }

        // ------------------------------------------------------------------ status / polling

        public async Task<QrPaymentStatusDto> GetQrStatusAsync(int userId, string qrCodeId, CancellationToken cancellationToken = default)
        {
            var payment = await GetOwnQrAsync(userId, qrCodeId, cancellationToken);
            var outcome = await ReconcileAsync(payment, cancellationToken);
            return await BuildStatusAsync(qrCodeId, outcome, cancellationToken);
        }

        public async Task<BookingPaymentStatusDto> GetBookingStatusAsync(int userId, int bookingId, string? qrCodeId, CancellationToken cancellationToken = default)
        {
            var booking = await _bookingRepository.GetByIdAsync(bookingId, cancellationToken);
            if (booking is null || booking.UserId != userId)
            {
                throw new NotFoundException("Booking not found.");
            }

            // Still waiting: ask Razorpay about this booking's open QR codes (covers a late or missing webhook)
            if (booking.Status == BookingStatus.Held)
            {
                var open = await _paymentRepository.GetOpenQrCodesAsync(booking.Id, null, cancellationToken);
                foreach (var qr in open)
                {
                    if (await ReconcileAsync(qr, cancellationToken) is not null)
                    {
                        booking = await _bookingRepository.GetByIdAsync(bookingId, cancellationToken) ?? booking;
                        break;
                    }
                }
            }

            string? problem = null;
            if (booking.Status != BookingStatus.Active && !string.IsNullOrWhiteSpace(qrCodeId))
            {
                var qr = await _paymentRepository.GetByOrderIdAsync(qrCodeId, cancellationToken);
                if (qr is not null && qr.UserId == userId && qr.BookingId == booking.Id && IsRefundCase(qr))
                {
                    problem = "Payment received, but your seat hold had ended and the seat was taken. The library will refund you.";
                }
            }

            var dto = BookingDto.FromEntity(booking, UtcNow);
            return new BookingPaymentStatusDto
            {
                BookingId = booking.Id,
                Status = booking.Status,
                IsPaid = booking.Status == BookingStatus.Active,
                HoldSecondsRemaining = dto.HoldSecondsRemaining,
                Problem = problem
            };
        }

        public async Task<QrPaymentStatusDto> MockPayAsync(int userId, string qrCodeId, CancellationToken cancellationToken = default)
        {
            if (_gateway is not MockPaymentGateway)
            {
                throw new NotFoundException("Simulated QR payments are only available with the Mock payment provider.");
            }

            var payment = await GetOwnQrAsync(userId, qrCodeId, cancellationToken);
            var paymentId = $"pay_mock_{Guid.NewGuid():N}"[..30];
            var raw = JsonSerializer.Serialize(new { source = "mock-qr", qrCodeId, paymentId });
            var outcome = await ConfirmAsync(payment, paymentId, raw, cancellationToken);
            return await BuildStatusAsync(qrCodeId, outcome, cancellationToken);
        }

        // ------------------------------------------------------------------ webhook

        public async Task HandleQrCreditedAsync(string qrCodeId, string paymentId, string rawPayload, CancellationToken cancellationToken = default)
        {
            var payment = await _paymentRepository.GetByOrderIdAsync(qrCodeId, cancellationToken);
            if (payment is null || payment.Method != PaymentMethods.UpiQr)
            {
                _logger.LogInformation("Ignoring qr_code.credited for unknown QR code {QrCodeId}", qrCodeId);
                return;
            }

            await ConfirmAsync(payment, paymentId, rawPayload, cancellationToken);
        }

        public async Task HandleQrClosedAsync(string qrCodeId, string? closeReason, CancellationToken cancellationToken = default)
        {
            var payment = await _paymentRepository.GetByOrderIdAsync(qrCodeId, cancellationToken);
            if (payment is null || payment.Method != PaymentMethods.UpiQr || payment.QrClosedAt is not null)
            {
                return;
            }

            // A paid QR code is confirmed by qr_code.credited; for an unpaid one just record that it is closed
            if (payment.Status == PaymentStatus.Created)
            {
                await _paymentRepository.MarkQrClosedAsync(qrCodeId, $"QR code closed at Razorpay ({closeReason ?? "unknown"})", cancellationToken);
                _logger.LogInformation("UPI QR code {QrCodeId} closed at Razorpay ({Reason})", qrCodeId, closeReason);
            }
        }

        // ------------------------------------------------------------------ closing

        public async Task OnPaymentConfirmedAsync(Payment payment, PaymentOutcome outcome, CancellationToken cancellationToken = default)
        {
            if (outcome != PaymentOutcome.Confirmed || payment.BookingId is not { } bookingId)
            {
                return;
            }

            try
            {
                // payment is the row as it was before confirming: FeeInvoiceId null = seat booking payment
                var open = await _paymentRepository.GetOpenQrCodesAsync(bookingId, payment.FeeInvoiceId, cancellationToken);
                foreach (var qr in open.Where(q => q.GatewayOrderId != payment.GatewayOrderId))
                {
                    await CloseAsync(qr, "Paid another way", cancellationToken);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The background job retries; the payment itself is already confirmed
                _logger.LogWarning(ex, "Could not close leftover UPI QR codes for booking {BookingId}", bookingId);
            }
        }

        public async Task<int> CloseStaleQrCodesAsync(CancellationToken cancellationToken = default)
        {
            var stale = await _paymentRepository.GetQrCodesToCloseAsync(cancellationToken);
            var closed = 0;
            foreach (var qr in stale)
            {
                try
                {
                    if (await CloseAsync(qr, "QR code expired or no longer needed", cancellationToken))
                    {
                        closed++;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Could not close UPI QR code {QrCodeId}", qr.GatewayOrderId);
                }
            }
            return closed;
        }

        // Closes the QR code at the gateway (unless its time already ran out), then checks once more whether it was
        // paid at the last moment. Returns false if the gateway could not be reached (the job tries again).
        private async Task<bool> CloseAsync(Payment qr, string reason, CancellationToken cancellationToken)
        {
            var expired = qr.QrCloseBy is { } closeBy && AsUtc(closeBy) <= UtcNow;
            if (!expired && !await _gateway.CloseUpiQrCodeAsync(qr.GatewayOrderId, cancellationToken))
            {
                return false;
            }

            var capturedPaymentId = await _gateway.GetCapturedQrPaymentIdAsync(qr.GatewayOrderId, cancellationToken);
            if (capturedPaymentId is not null)
            {
                var raw = JsonSerializer.Serialize(new { source = "qr-close-check", qrCodeId = qr.GatewayOrderId, paymentId = capturedPaymentId });
                await ConfirmAsync(qr, capturedPaymentId, raw, cancellationToken);
                return true;
            }

            await _paymentRepository.MarkQrClosedAsync(qr.GatewayOrderId, reason, cancellationToken);
            _logger.LogInformation("UPI QR code {QrCodeId} closed: {Reason}", qr.GatewayOrderId, reason);
            return true;
        }

        // ------------------------------------------------------------------ helpers

        // Unpaid QR code: asks the gateway whether it was paid and confirms it. Returns the outcome, or null if not paid.
        private async Task<PaymentOutcome?> ReconcileAsync(Payment qr, CancellationToken cancellationToken)
        {
            if (qr.Status != PaymentStatus.Created)
            {
                return null;
            }

            string? capturedPaymentId;
            try
            {
                capturedPaymentId = await _gateway.GetCapturedQrPaymentIdAsync(qr.GatewayOrderId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Could not check UPI QR code {QrCodeId} with the gateway", qr.GatewayOrderId);
                return null;
            }

            if (capturedPaymentId is null)
            {
                return null;
            }

            var raw = JsonSerializer.Serialize(new { source = "qr-status-check", qrCodeId = qr.GatewayOrderId, paymentId = capturedPaymentId });
            return await ConfirmAsync(qr, capturedPaymentId, raw, cancellationToken);
        }

        // Same confirmation as checkout payments, then tidies up: this QR is single-use (closed at Razorpay once paid)
        // and any other open QR code for the same seat / fee is closed.
        private async Task<PaymentOutcome> ConfirmAsync(Payment qr, string paymentId, string raw, CancellationToken cancellationToken)
        {
            var (outcome, bookingId) = await _bookingRepository.ConfirmPaymentAsync(qr.GatewayOrderId, paymentId, raw, cancellationToken);

            if (outcome is PaymentOutcome.SeatLost or PaymentOutcome.InvoiceClosed)
            {
                _logger.LogWarning("UPI QR {QrCodeId} (booking {BookingId}) was paid but could not be applied ({Outcome}). REFUND REQUIRED.",
                    qr.GatewayOrderId, bookingId, outcome);
            }
            else
            {
                _logger.LogInformation("UPI QR {QrCodeId} confirmed booking {BookingId} ({Outcome})", qr.GatewayOrderId, bookingId, outcome);
            }

            try
            {
                await _paymentRepository.MarkQrClosedAsync(qr.GatewayOrderId, "Paid", cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Could not mark paid UPI QR code {QrCodeId} as closed", qr.GatewayOrderId);
            }

            await OnPaymentConfirmedAsync(qr, outcome, cancellationToken);
            return outcome;
        }

        private async Task<QrPaymentStatusDto> BuildStatusAsync(string qrCodeId, PaymentOutcome? justConfirmed, CancellationToken cancellationToken)
        {
            var payment = await _paymentRepository.GetByOrderIdAsync(qrCodeId, cancellationToken)
                ?? throw new NotFoundException("QR code not found.");

            var dto = new QrPaymentStatusDto { QrCodeId = qrCodeId };

            if (payment.Status == PaymentStatus.Success)
            {
                dto.State = QrPaymentState.Paid;
                if (IsRefundCase(payment))
                {
                    // usp_Booking_ConfirmPayment's refund reasons: "Paid a fee that was ..." vs "Paid after the seat hold ended ..."
                    var feeCase = payment.FailureReason!.StartsWith("Paid a fee", StringComparison.OrdinalIgnoreCase);
                    dto.Outcome = feeCase ? PaymentOutcome.InvoiceClosed : PaymentOutcome.SeatLost;
                    dto.Message = feeCase
                        ? "Payment received, but this fee was already paid or cancelled. The library will refund you."
                        : "Payment received, but your seat hold had ended and the seat was taken. The library will refund you.";
                }
                else
                {
                    dto.Outcome = justConfirmed == PaymentOutcome.Confirmed ? PaymentOutcome.Confirmed : PaymentOutcome.AlreadyProcessed;
                    dto.Message = "Payment successful. Thank you!";
                }
            }
            else if (payment.Status == PaymentStatus.Created
                     && payment.QrClosedAt is null
                     && payment.QrCloseBy is { } closeBy && AsUtc(closeBy) > UtcNow)
            {
                dto.State = QrPaymentState.Pending;
                dto.Message = "Waiting for payment…";
            }
            else
            {
                dto.State = QrPaymentState.Closed;
                dto.Message = "This QR code has expired. Please generate a new one or use Pay with UPI.";
            }

            if (payment.BookingId is { } bookingId && await _bookingRepository.GetByIdAsync(bookingId, cancellationToken) is { } booking)
            {
                dto.Booking = BookingDto.FromEntity(booking, UtcNow);
            }
            return dto;
        }

        // usp_Booking_ConfirmPayment stores a FailureReason on a successful payment only when a refund is needed
        private static bool IsRefundCase(Payment payment)
            => payment.Status == PaymentStatus.Success && !string.IsNullOrWhiteSpace(payment.FailureReason);

        private async Task<Payment> GetOwnQrAsync(int userId, string qrCodeId, CancellationToken cancellationToken)
        {
            var payment = await _paymentRepository.GetByOrderIdAsync(qrCodeId, cancellationToken);
            if (payment is null || payment.UserId != userId || payment.Method != PaymentMethods.UpiQr)
            {
                throw new NotFoundException("QR code not found.");
            }
            return payment;
        }

        private UpiQrCodeDto ToDto(Payment qr, string description)
        {
            var closeBy = AsUtc(qr.QrCloseBy ?? UtcNow);
            return new UpiQrCodeDto
            {
                Provider = qr.Gateway,
                QrCodeId = qr.GatewayOrderId,
                ImageUrl = qr.QrImageUrl,
                AmountInPaise = (long)Math.Round(qr.Amount * 100, MidpointRounding.AwayFromZero),
                Amount = qr.Amount,
                Currency = qr.Currency,
                Description = description,
                CloseBy = closeBy,
                SecondsRemaining = Math.Max(0, (int)(closeBy - UtcNow).TotalSeconds)
            };
        }

        private static string DescribeBooking(BookingDetails booking)
            => $"Seat {booking.SeatLabel} ({booking.SectionName}) - first month";

        // Database values are UTC (SYSUTCDATETIME) but come back as DateTimeKind.Unspecified
        private static DateTime AsUtc(DateTime value)
            => value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }
}
