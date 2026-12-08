namespace Store.Domain.Messaging;

using Store.Domain.Events;

/// <summary>
/// Contrato do barramento de eventos particionado por chave (ProductId) para serialização do acesso ao estoque (OE1).
/// </summary>
public interface IPartitionedEventBus
{
    int PartitionCount { get; }
    int ComputePartition(Guid productId);
    Task PublishOrderSubmittedAsync(OrderSubmittedEvent evt, CancellationToken cancellationToken = default);
}
