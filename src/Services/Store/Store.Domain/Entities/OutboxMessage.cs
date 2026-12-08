namespace Store.Domain.Entities;

/// <summary>
/// Representa um registro na tabela de saída transacional (Transactional Outbox — OE2 / RNF07).
/// Garante que a persistência do estado do pedido e o agendamento do evento ocorram na mesma transação ACID.
/// </summary>
public class OutboxMessage
{
    public Guid Id { get; set; }
    public Guid AggregateId { get; set; }
    public int AggregateVersion { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string RoutingKey { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;
    public string? CorrelationId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string? Error { get; set; }

    public static OutboxMessage Create(
        Guid aggregateId,
        int aggregateVersion,
        string eventType,
        string routingKey,
        string payload,
        string? correlationId = null)
    {
        return new OutboxMessage
        {
            Id = Guid.NewGuid(),
            AggregateId = aggregateId,
            AggregateVersion = aggregateVersion,
            EventType = eventType,
            RoutingKey = routingKey,
            Payload = payload,
            CorrelationId = correlationId,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }
}
