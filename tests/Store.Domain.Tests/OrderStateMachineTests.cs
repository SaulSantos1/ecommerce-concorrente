namespace Store.Domain.Tests;

using Store.Domain.Entities;
using Store.Domain.Enums;
using Store.Domain.Exceptions;

public class OrderStateMachineTests
{
    private readonly Guid _sampleProductId = Guid.NewGuid();

    [Fact]
    public void CreateOrder_WithValidDataAndOneUnit_ShouldInitializeInCreatedState()
    {
        // Act
        var order = Order.Create(_sampleProductId, 48.00m, "João Silva", "joao@example.com", quantity: 1);

        // Assert
        Assert.NotEqual(Guid.Empty, order.Id);
        Assert.Equal(_sampleProductId, order.ProductId);
        Assert.Equal(1, order.Quantity);
        Assert.Equal(48.00m, order.TotalAmount);
        Assert.Equal("João Silva", order.CustomerName);
        Assert.Equal("joao@example.com", order.CustomerEmail);
        Assert.Equal(OrderStatus.Created, order.Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(-1)]
    public void CreateOrder_WithQuantityDifferentFromOne_ShouldThrowArgumentOutOfRangeException_RN03(int invalidQuantity)
    {
        // RN03: Cada pedido corresponde a uma unidade de um único produto
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Order.Create(_sampleProductId, 48.00m, "João Silva", "joao@example.com", quantity: invalidQuantity));

        Assert.Contains("RN03", exception.Message);
    }

    [Fact]
    public void HappyPath_Created_To_StockReserved_To_PaymentApproved_To_Confirmed_ShouldSucceed()
    {
        // Arrange
        var order = Order.Create(_sampleProductId, 48.00m, "João Silva", "joao@example.com");

        // Act & Assert 1: Created -> StockReserved
        order.ReserveStock();
        Assert.Equal(OrderStatus.StockReserved, order.Status);

        // Act & Assert 2: StockReserved -> PaymentApproved
        order.ApprovePayment();
        Assert.Equal(OrderStatus.PaymentApproved, order.Status);

        // Act & Assert 3: PaymentApproved -> Confirmed
        order.Confirm();
        Assert.Equal(OrderStatus.Confirmed, order.Status);
    }

    [Fact]
    public void RejectionPath_Created_To_StockReserved_To_PaymentFailed_To_ReservationReleased_ShouldSucceed()
    {
        // Arrange
        var order = Order.Create(_sampleProductId, 48.00m, "João Silva", "joao@example.com");

        // Act & Assert 1: Created -> StockReserved
        order.ReserveStock();
        Assert.Equal(OrderStatus.StockReserved, order.Status);

        // Act & Assert 2: StockReserved -> PaymentFailed
        order.FailPayment("Cartão sem limite");
        Assert.Equal(OrderStatus.PaymentFailed, order.Status);
        Assert.Equal("Cartão sem limite", order.FailureReason);

        // Act & Assert 3: PaymentFailed -> ReservationReleased
        order.ReleaseReservation();
        Assert.Equal(OrderStatus.ReservationReleased, order.Status);
    }

    [Fact]
    public void DirectTransition_From_Created_To_Confirmed_ShouldBeRejected_RN04()
    {
        // Arrange
        var order = Order.Create(_sampleProductId, 48.00m, "João Silva", "joao@example.com");

        // Act & Assert (RN04)
        var ex = Assert.Throws<InvalidOrderStateTransitionException>(() => order.Confirm());
        Assert.Equal(OrderStatus.Created, ex.CurrentStatus);
        Assert.Equal(OrderStatus.Confirmed, ex.AttemptedStatus);
        Assert.Equal(order.Id, ex.OrderId);
    }

    [Fact]
    public void DirectTransition_From_Created_To_PaymentApproved_ShouldBeRejected_RN04()
    {
        var order = Order.Create(_sampleProductId, 48.00m, "João Silva", "joao@example.com");

        var ex = Assert.Throws<InvalidOrderStateTransitionException>(() => order.ApprovePayment());
        Assert.Equal(OrderStatus.Created, ex.CurrentStatus);
        Assert.Equal(OrderStatus.PaymentApproved, ex.AttemptedStatus);
    }

    [Fact]
    public void Transition_From_StockReserved_To_Confirmed_WithoutPayment_ShouldBeRejected_RN04()
    {
        var order = Order.Create(_sampleProductId, 48.00m, "João Silva", "joao@example.com");
        order.ReserveStock();

        var ex = Assert.Throws<InvalidOrderStateTransitionException>(() => order.Confirm());
        Assert.Equal(OrderStatus.StockReserved, ex.CurrentStatus);
        Assert.Equal(OrderStatus.Confirmed, ex.AttemptedStatus);
    }

    [Fact]
    public void Transition_From_PaymentApproved_To_PaymentFailed_ShouldBeRejected_RN04()
    {
        var order = Order.Create(_sampleProductId, 48.00m, "João Silva", "joao@example.com");
        order.ReserveStock();
        order.ApprovePayment();

        var ex = Assert.Throws<InvalidOrderStateTransitionException>(() => order.FailPayment("Erro"));
        Assert.Equal(OrderStatus.PaymentApproved, ex.CurrentStatus);
        Assert.Equal(OrderStatus.PaymentFailed, ex.AttemptedStatus);
    }

    [Fact]
    public void AnyTransition_From_Confirmed_ShouldBeRejected_RN04()
    {
        var order = Order.Create(_sampleProductId, 48.00m, "João Silva", "joao@example.com");
        order.ReserveStock();
        order.ApprovePayment();
        order.Confirm();

        // Estado terminal: nenhuma transição permitida
        Assert.Throws<InvalidOrderStateTransitionException>(() => order.ReserveStock());
        Assert.Throws<InvalidOrderStateTransitionException>(() => order.ApprovePayment());
        Assert.Throws<InvalidOrderStateTransitionException>(() => order.FailPayment("Tentativa inválida"));
        Assert.Throws<InvalidOrderStateTransitionException>(() => order.ReleaseReservation());
    }

    [Fact]
    public void AnyTransition_From_ReservationReleased_ShouldBeRejected_RN04()
    {
        var order = Order.Create(_sampleProductId, 48.00m, "João Silva", "joao@example.com");
        order.ReserveStock();
        order.FailPayment("Recusado");
        order.ReleaseReservation();

        // Assert.Throws
        Assert.Throws<InvalidOrderStateTransitionException>(() => order.ReserveStock());
        Assert.Throws<InvalidOrderStateTransitionException>(() => order.ApprovePayment());
        Assert.Throws<InvalidOrderStateTransitionException>(() => order.Confirm());
        Assert.Throws<InvalidOrderStateTransitionException>(() => order.FailPayment("Tentativa inválida"));
    }

    [Fact]
    public void AggregateVersion_ShouldIncrementOnEveryTransition_AndDetectStaleEvents_RN05()
    {
        var order = Order.Create(_sampleProductId, 48.00m, "Saul Santos", "saulmarinho@example.com.br");
        Assert.Equal(1, order.Version);
        Assert.False(order.IsEventVersionStale(1));

        order.ReserveStock();
        Assert.Equal(2, order.Version);
        Assert.True(order.IsEventVersionStale(1)); // RN05: versão 1 agora é obsoleta
        Assert.False(order.IsEventVersionStale(2));

        order.ApprovePayment();
        Assert.Equal(3, order.Version);

        order.Confirm();
        Assert.Equal(4, order.Version);
        Assert.True(order.IsEventVersionStale(3));
    }

    [Fact]
    public void RejectByOutOfStock_FromCreated_ShouldTransitionToRejectedOutOfStock_AndIncrementVersion()
    {
        var order = Order.Create(_sampleProductId, 48.00m, "Saul Santos", "saulmarinho@example.com.br");

        order.RejectByOutOfStock("Lote esgotado na fila particionada.");

        Assert.Equal(OrderStatus.RejectedOutOfStock, order.Status);
        Assert.Equal(2, order.Version);
        Assert.Equal("Lote esgotado na fila particionada.", order.FailureReason);
        Assert.Throws<InvalidOrderStateTransitionException>(() => order.ReserveStock());
    }

    [Fact]
    public void ReserveStock_ShouldSet15MinutesValidityByDefault_AndDetectExpiration_RN02()
    {
        var order = Order.Create(_sampleProductId, 48.00m, "Saul Santos", "saulmarinho@example.com.br", 1, "Pix", "tok_pix_instant");

        order.ReserveStock();

        Assert.NotNull(order.ReservedAt);
        Assert.NotNull(order.ReservationExpiresAt);
        Assert.Equal(TimeSpan.FromMinutes(15), order.ReservationExpiresAt!.Value - order.ReservedAt!.Value);
        Assert.False(order.IsReservationExpired(order.ReservedAt.Value.AddMinutes(14)));
        Assert.True(order.IsReservationExpired(order.ReservedAt.Value.AddMinutes(15)));
    }

    [Fact]
    public void CreateOrder_ShouldSanitizeRawPaymentDataIntoOpaqueToken_RNF16_RF03()
    {
        var order = Order.Create(
            _sampleProductId,
            56.00m,
            "Saul Santos",
            "saulmarinho@example.com.br",
            quantity: 1,
            paymentMethod: "Card",
            paymentToken: "5555444433339876");

        Assert.Equal("Card", order.PaymentMethod);
        Assert.Equal("tok_card_9876", order.PaymentToken);
        Assert.DoesNotContain("555544443333", order.PaymentToken);
    }
}
