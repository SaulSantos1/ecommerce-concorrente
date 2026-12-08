namespace Store.Domain.Exceptions;

using Store.Domain.Enums;

/// <summary>
/// Exceção lançada quando há tentativa de transição de estado não prevista (RN04).
/// </summary>
public class InvalidOrderStateTransitionException : DomainException
{
    public Guid OrderId { get; }
    public OrderStatus CurrentStatus { get; }
    public OrderStatus AttemptedStatus { get; }

    public InvalidOrderStateTransitionException(Guid orderId, OrderStatus currentStatus, OrderStatus attemptedStatus)
        : base($"Transição inválida para o pedido {orderId}: de '{currentStatus}' para '{attemptedStatus}'.")
    {
        OrderId = orderId;
        CurrentStatus = currentStatus;
        AttemptedStatus = attemptedStatus;
    }
}
