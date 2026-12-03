using LibraryManagement.Models.Entities;

namespace LibraryManagement.DataAccess.IRepositories
{
    public interface IPaymentRepository
    {
        Task<int> CreateAsync(Payment payment, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<Payment>> GetByUserAsync(int userId, CancellationToken cancellationToken = default);
        Task<Payment?> GetByOrderIdAsync(string gatewayOrderId, CancellationToken cancellationToken = default);
        Task MarkFailedAsync(string gatewayOrderId, string? gatewayPaymentId, string? reason, string? rawResponse, CancellationToken cancellationToken = default);

        // Razorpay dynamic UPI QR codes (Method = UpiQr; GatewayOrderId = qr_code_id)
        Task<int> CreateQrAsync(Payment payment, CancellationToken cancellationToken = default);
        // feeInvoiceId null = the seat booking QR codes of bookingId
        Task<IReadOnlyList<Payment>> GetOpenQrCodesAsync(int bookingId, int? feeInvoiceId, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<Payment>> GetQrCodesToCloseAsync(CancellationToken cancellationToken = default);
        Task MarkQrClosedAsync(string qrCodeId, string reason, CancellationToken cancellationToken = default);
    }
}
