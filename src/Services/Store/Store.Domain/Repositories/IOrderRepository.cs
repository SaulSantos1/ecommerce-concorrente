namespace Store.Domain.Repositories;

using Store.Domain.Entities;

public enum WebhookNotificationOutcome
{
    Confirmed = 1,
    RejectedAndCompensated = 2,
    DuplicateIgnored = 3,
    OutOfOrderOrStaleDiscarded = 4,
    OrderNotFound = 5
}

/// <summary>
/// Contrato do repositório de pedidos com suporte a Transactional Outbox (OE2 / RNF07),
/// Idempotência (RN05 / RN07 / RNF06), Expiração Condicional de Reservas (OE4 / RF04 / RN02)
/// e Dead-Letter Queue (RNF11).
/// </summary>
public interface IOrderRepository
{
    Task CreateAsync(Order order, CancellationToken cancellationToken = default);
    Task UpdateAsync(Order order, CancellationToken cancellationToken = default);
    Task<Order?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<(bool CreatedNewOrder, IdempotencyRecord? ExistingIdempotency)> CreateWithOutboxAsync(
        Order order,
        OutboxMessage outboxMessage,
        IdempotencyRecord? idempotencyRecord = null,
        CancellationToken cancellationToken = default);

    Task<IdempotencyRecord?> GetIdempotencyRecordAsync(string key, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OutboxMessage>> FetchUnprocessedOutboxBatchAsync(int batchSize = 50, CancellationToken cancellationToken = default);
    Task MarkOutboxProcessedAsync(Guid outboxId, CancellationToken cancellationToken = default);
    Task MarkOutboxBatchProcessedAsync(IReadOnlyList<Guid> outboxIds, CancellationToken cancellationToken = default);
    Task MarkOutboxFailedAsync(Guid outboxId, string error, CancellationToken cancellationToken = default);
    Task<int> RejectRemainingCreatedOrdersWhenDepletedAsync(Guid productId, CancellationToken cancellationToken = default);

    Task<bool> TryRecordProcessedMessageAsync(
        Guid messageId,
        string consumerName,
        Guid aggregateId,
        int aggregateVersion,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// RF04 / RN02: Busca pedidos cuja reserva (StockReserved) venceu sem confirmação de pagamento.
    /// </summary>
    Task<IReadOnlyList<Order>> FetchExpiredReservedOrdersAsync(
        DateTimeOffset referenceNow,
        int batchSize = 50,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// RF04 / OE4: Expira condicionalmente uma reserva vencida (somente se ainda estiver em StockReserved)
    /// e devolve +1 unidade ao estoque na mesma transação atômica, impedindo devolução duplicada.
    /// </summary>
    Task<bool> TryConditionalExpireReservationAsync(
        Guid orderId,
        string reason,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// RF03 / RNF06 / RN05: Processa notificação assíncrona (Webhook) do gateway de forma atômica,
    /// idempotente e protegida contra eventos fora de ordem ou reservas já expiradas.
    /// </summary>
    Task<WebhookNotificationOutcome> TryApplyPaymentWebhookAtomicAsync(
        Guid notificationId,
        Guid orderId,
        bool approved,
        string transactionId,
        string? failureReason,
        int? eventAggregateVersion = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// RNF11: Persiste mensagem encaminhada à Dead-Letter Queue (DLQ) com causa classificada.
    /// </summary>
    Task RecordDeadLetterMessageAsync(DeadLetterMessage message, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DeadLetterMessage>> GetDeadLetterMessagesAsync(CancellationToken cancellationToken = default);
}
