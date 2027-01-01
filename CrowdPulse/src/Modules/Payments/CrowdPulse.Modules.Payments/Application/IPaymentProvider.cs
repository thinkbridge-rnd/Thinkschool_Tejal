namespace CrowdPulse.Modules.Payments.Application;

/// <summary>
/// Port for an external payment gateway. A simulated adapter is planned under Infrastructure.
/// The payment ID is the idempotency key, so retries cannot charge or refund twice.
/// </summary>
public interface IPaymentProvider
{
    /// <returns>The page where the customer pays. The outcome arrives later.</returns>
    Task<Uri> StartAsync(Guid paymentId, decimal amount, string currency, CancellationToken cancellationToken);

    Task RefundAsync(Guid paymentId, CancellationToken cancellationToken);
}
