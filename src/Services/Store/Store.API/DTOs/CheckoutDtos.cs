namespace Store.API.DTOs;

/// <summary>
/// Dados de requisição para o checkout (RF02 / RF03 / RNF16).
/// Suporta Cartão (Card), Transferência Instantânea (Pix) e Boleto usando token opaco.
/// </summary>
public record CheckoutRequest(
    Guid ProductId,
    string CustomerName,
    string CustomerEmail,
    string? PaymentMethod = "Card",
    string? PaymentToken = null
);

/// <summary>
/// Resposta de sucesso do checkout síncrono (Estratégia 1 — Marco 1).
/// </summary>
public record CheckoutSuccessResponse(
    Guid OrderId,
    string Status,
    Guid ProductId,
    string ProductName,
    decimal TotalAmount,
    string TransactionId,
    string Message,
    string PaymentMethod = "Card"
);

/// <summary>
/// Resposta imediata (202 Accepted) do checkout assíncrono com Transactional Outbox (Estratégia 2 — Fatia 3 / Marco 2).
/// </summary>
public record CheckoutAcceptedResponse(
    Guid OrderId,
    string Status,
    Guid ProductId,
    string ProductName,
    decimal TotalAmount,
    int AggregateVersion,
    string StatusUrl,
    string Message,
    string PaymentMethod = "Card",
    string PaymentToken = "tok_card_visa"
);

/// <summary>
/// Estado detalhado do pedido para acompanhamento assíncrono pelo cliente web e testes (RF02 / RNF03 / RN02 / RF03).
/// </summary>
public record OrderStatusResponse(
    Guid OrderId,
    Guid ProductId,
    int Quantity,
    decimal TotalAmount,
    string CustomerName,
    string CustomerEmail,
    string Status,
    bool IsTerminal,
    int Version,
    string? FailureReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string PaymentMethod = "Card",
    string PaymentToken = "tok_card_visa",
    string? GatewayChargeId = null,
    DateTimeOffset? ReservedAt = null,
    DateTimeOffset? ReservationExpiresAt = null
);

/// <summary>
/// Payload recebido no endpoint POST /api/webhooks/payment (RF03 / RNF15).
/// </summary>
public record PaymentWebhookRequest(
    Guid NotificationId,
    Guid OrderId,
    string? TransactionId,
    string? PaymentMethod,
    decimal Amount,
    bool Approved,
    string? FailureReason = null,
    int? AggregateVersion = null
);

public record PaymentWebhookResponse(
    Guid NotificationId,
    Guid OrderId,
    string Outcome,
    DateTimeOffset ProcessedAt
);

/// <summary>
/// Resposta tipada para erros de negócio e esgotamento de estoque (RF02).
/// </summary>
public record CheckoutErrorResponse(
    string Code,
    string Message,
    Guid? ProductId = null,
    Guid? OrderId = null
);
