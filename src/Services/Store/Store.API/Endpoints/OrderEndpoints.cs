namespace Store.API.Endpoints;

using Store.API.DTOs;
using Store.Domain.Enums;
using Store.Domain.Repositories;

public static class OrderEndpoints
{
    public static void MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/orders")
                       .WithTags("Orders (Fatias 3 e 4 — Acompanhamento Assíncrono)");

        group.MapGet("/{id:guid}", async (
            Guid id,
            IOrderRepository orderRepository,
            CancellationToken ct) =>
        {
            var order = await orderRepository.GetByIdAsync(id, ct);
            if (order is null)
            {
                return Results.NotFound(new CheckoutErrorResponse(
                    Code: "ORDER_NOT_FOUND",
                    Message: $"Pedido {id} não encontrado.",
                    OrderId: id
                ));
            }

            var isTerminal = order.Status is OrderStatus.Confirmed
                          or OrderStatus.ReservationReleased
                          or OrderStatus.RejectedOutOfStock;

            return Results.Ok(new OrderStatusResponse(
                OrderId: order.Id,
                ProductId: order.ProductId,
                Quantity: order.Quantity,
                TotalAmount: order.TotalAmount,
                CustomerName: order.CustomerName,
                CustomerEmail: order.CustomerEmail,
                Status: order.Status.ToString(),
                IsTerminal: isTerminal,
                Version: order.Version,
                FailureReason: order.FailureReason,
                CreatedAt: order.CreatedAt,
                UpdatedAt: order.UpdatedAt,
                PaymentMethod: order.PaymentMethod,
                PaymentToken: order.PaymentToken,
                GatewayChargeId: order.GatewayChargeId,
                ReservedAt: order.ReservedAt,
                ReservationExpiresAt: order.ReservationExpiresAt
            ));
        })
        .WithName("GetOrderById")
        .WithSummary("Consulta o estado atual, meio de pagamento tokenizado, validade da reserva e versão do agregado de um pedido");
    }
}
