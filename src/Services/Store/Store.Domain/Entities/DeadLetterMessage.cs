namespace Store.Domain.Entities;

/// <summary>
/// RNF11: Registro persistente de mensagens encaminhadas à fila de mensagens mortas (Dead-Letter Queue — DLQ)
/// após esgotamento das tentativas ou falha irrecuperável, sempre com causa classificada.
/// </summary>
public sealed class DeadLetterMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MessageId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string RoutingKey { get; set; } = string.Empty;
    public Guid AggregateId { get; set; }
    public string Payload { get; set; } = string.Empty;
    public string FailureReason { get; set; } = string.Empty;
    public string ExceptionType { get; set; } = string.Empty;
    public int RetryCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
