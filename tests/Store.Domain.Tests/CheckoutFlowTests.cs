namespace Store.Domain.Tests;

using Store.Domain.Entities;
using Store.Domain.Enums;

public class CheckoutFlowTests
{
    [Fact]
    public void SuccessfulCheckoutFlow_ShouldConfirmOrderAndMaintainStatusSequence()
    {
        // 1. Arrange
        var productId = Guid.NewGuid();
        var order = Order.Create(productId, 48.00m, "Saul Santos", "saulmarinho@example.com.br", quantity: 1);
        Assert.Equal(OrderStatus.Created, order.Status);

        // 2. Act: Reserva de estoque
        order.ReserveStock();
        Assert.Equal(OrderStatus.StockReserved, order.Status);

        // 3. Act: Aprovação do pagamento
        order.ApprovePayment();
        Assert.Equal(OrderStatus.PaymentApproved, order.Status);

        // 4. Act: Confirmação final do pedido
        order.Confirm();
        Assert.Equal(OrderStatus.Confirmed, order.Status);
    }

    [Fact]
    public void RejectedPaymentCheckoutFlow_ShouldReleaseReservationAndRecordReason()
    {
        // 1. Arrange
        var productId = Guid.NewGuid();
        var order = Order.Create(productId, 52.00m, "Carlos", "carlos@example.com", quantity: 1);

        // 2. Act: Reserva de estoque
        order.ReserveStock();
        Assert.Equal(OrderStatus.StockReserved, order.Status);

        // 3. Act: Falha no pagamento
        order.FailPayment("Limite insuficiente");
        Assert.Equal(OrderStatus.PaymentFailed, order.Status);
        Assert.Equal("Limite insuficiente", order.FailureReason);

        // 4. Act: Compensação e liberação da reserva
        order.ReleaseReservation();
        Assert.Equal(OrderStatus.ReservationReleased, order.Status);
    }
}
