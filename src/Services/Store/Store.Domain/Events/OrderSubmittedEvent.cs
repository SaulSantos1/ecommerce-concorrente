namespace Store.Domain.Events;

/// <summary>
/// Evento de domínio publicado via Transactional Outbox quando um pedido é aceito no checkout assíncrono (Fatias 3 e 4).
/// É roteado por ProductId na exchange particionada para serializar a reserva de estoque por produto (OE1).
/// </summary>
public record OrderSubmittedEvent(
    Guid MessageId,
    Guid OrderId,
    Guid ProductId,
    int AggregateVersion,
    decimal TotalAmount,
    string CustomerName,
    string CustomerEmail,
    string? CorrelationId,
    DateTimeOffset SubmittedAt,
    string PaymentMethod = "Card",
    string PaymentToken = "tok_card_visa"
);
