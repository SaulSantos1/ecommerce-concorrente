namespace PaymentGateway.API.DTOs;

/// <summary>
/// Dados da cobrança recebidos pelo gateway externo (RF03 / RNF16).
/// Suporta Cartão (Card), Transferência Instantânea (Pix) e Boleto usando exclusivamente token opaco.
/// </summary>
public record ProcessPaymentRequest(
    Guid OrderId,
    decimal Amount,
    string CustomerName,
    string CustomerEmail,
    string PaymentMethod = "Card",
    string PaymentToken = "tok_card_visa",
    string? IdempotencyKey = null,
    string? WebhookCallbackUrl = null
);

/// <summary>
/// Resposta da autorização ou criação de intenção de cobrança no gateway.
/// </summary>
public record ProcessPaymentResponse(
    bool Approved,
    string TransactionId,
    string? FailureReason,
    bool IsPendingWebhook = false,
    bool IsCircuitBreakerOpen = false
);

/// <summary>
/// Payload da notificação assíncrona (Webhook) enviada pelo gateway à Store.API (RF03 / RNF15).
/// </summary>
public record PaymentWebhookPayload(
    Guid NotificationId,
    Guid OrderId,
    string TransactionId,
    string PaymentMethod,
    decimal Amount,
    bool Approved,
    string? FailureReason,
    int AggregateVersion,
    DateTimeOffset OccurredAt
);

/// <summary>
/// Configuração dinâmica dos modos de falha do simulador para testes determinísticos do Marco 3.
/// </summary>
public record SimulatorModeRequest(
    bool ForceUnavailable503 = false,
    int SimulatedTimeoutMs = 0,
    bool ForceAsyncWebhookOnly = false
);
