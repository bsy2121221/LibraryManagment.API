namespace LibraryManagement.Models.Enums
{
    // Values of dbo.Payments.Method
    public static class PaymentMethods
    {
        // Razorpay Checkout (UPI app / intent) order: GatewayOrderId = order_xxx
        public const string Checkout = "Checkout";

        // Razorpay dynamic single-use UPI QR code: GatewayOrderId = qr_xxx
        public const string UpiQr = "UpiQr";
    }
}
