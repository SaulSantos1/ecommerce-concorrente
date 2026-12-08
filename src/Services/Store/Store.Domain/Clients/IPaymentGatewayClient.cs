namespace Store.Domain.Clients;

public record ProcessPaymentRequest(
    Guid OrderId,
    decimal Amount,
    string CustomerName,
    string CustomerEmail,
    string PaymentMethod = "Card",
    string PaymentToken = "tok_card_visa",
    string? IdempotencyKey = null,
    string? WebhookCallbackUrl = null,
    string? CorrelationId = null
);

public record ProcessPaymentResponse(
    bool Approved,
    string TransactionId,
    string? FailureReason,
    bool IsPendingWebhook = false,
    bool IsCircuitBreakerOpen = false
);

/// <summary>
/// Contrato de integração com o gateway externo de pagamentos (RF03 / OE3 / Fatias 1 a 4).
/// </summary>
public interface IPaymentGatewayClient
{
    Task<ProcessPaymentResponse> ProcessPaymentAsync(ProcessPaymentRequest request, CancellationToken cancellationToken = default);
    Task<bool> CancelChargeAsync(Guid orderId, string? transactionId = null, CancellationToken cancellationToken = default);
}
