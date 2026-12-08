namespace Store.Domain.Enums;

/// <summary>
/// Representa os estados possíveis do ciclo de vida de um pedido (Fatias 1, 2 e 3).
/// Transições explícitas:
/// Created -> StockReserved -> PaymentApproved -> Confirmed
///        \                 \-> PaymentFailed  -> ReservationReleased
///         \-> RejectedOutOfStock (Checkout assíncrono — Fatia 3)
/// </summary>
public enum OrderStatus
{
    Created = 1,
    StockReserved = 2,
    PaymentApproved = 3,
    Confirmed = 4,
    PaymentFailed = 5,
    ReservationReleased = 6,
    RejectedOutOfStock = 7
}
