using System.Net;
using System.Net.Http.Json;
using Dapper;
using Store.API.DTOs;
using Store.Domain.Entities;
using Store.Domain.Enums;
using Store.IntegrationTests.Fixtures;

namespace Store.IntegrationTests;

[Collection("StoreApiCollection")]
public class CheckoutApiTests
{
    private readonly HttpClient _client;
    private readonly StoreApiFactory _factory;

    public CheckoutApiTests(StoreApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Checkout_SuccessfulPurchase_ReservesStock_ConfirmsOrder_AndUpdatesPostgres()
    {
        // 1. Arrange - Selecionar Serra do Caparaó
        var productId = Guid.Parse("11111111-1111-1111-1111-111111111111");

        await using var connection = await _factory.CreateDbConnectionAsync();
        var initialStock = await connection.ExecuteScalarAsync<int>(
            "SELECT stock_quantity FROM products WHERE id = @Id;", new { Id = productId });

        Assert.True(initialStock > 0, "O produto deve ter estoque disponível para o teste.");

        var request = new CheckoutRequest(
            ProductId: productId,
            CustomerName: "Saul Santos",
            CustomerEmail: "saulmarinho@example.com.br"
        );

        // 2. Act - Checkout Síncrono
        var response = await _client.PostAsJsonAsync("/api/checkout", request);

        // 3. Assert - Resposta HTTP
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CheckoutSuccessResponse>();
        Assert.NotNull(result);
        Assert.Equal(OrderStatus.Confirmed.ToString(), result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.TransactionId));
        Assert.NotEqual(Guid.Empty, result.OrderId);

        // 4. Assert - Estado Real no PostgreSQL
        var finalStock = await connection.ExecuteScalarAsync<int>(
            "SELECT stock_quantity FROM products WHERE id = @Id;", new { Id = productId });

        // Verifica decremento atômico de 1 unidade
        Assert.Equal(initialStock - 1, finalStock);

        // Verifica pedido persistido no banco com status Confirmado
        var order = await connection.QuerySingleOrDefaultAsync<DbOrderRow>(
            "SELECT id, product_id, quantity, status, customer_name, customer_email, total_amount, failure_reason FROM orders WHERE id = @Id;", 
            new { Id = result.OrderId });

        Assert.NotNull(order);
        Assert.Equal(productId, order.product_id);
        Assert.Equal(1, order.quantity);
        Assert.Equal("Confirmed", order.status);
        Assert.Equal("Saul Santos", order.customer_name);
        Assert.Equal("saulmarinho@example.com.br", order.customer_email);
        Assert.Equal(48.00m, order.total_amount);
        Assert.Null(order.failure_reason);
    }

    [Fact]
    public async Task Checkout_OutOfStock_Returns422_WithCodeOutOfStock_AndPreservesStock()
    {
        // 1. Arrange - Criar produto exclusivo com estoque zero
        var exhaustedProductId = Guid.NewGuid();
        await using var connection = await _factory.CreateDbConnectionAsync();

        await connection.ExecuteAsync(@"
            INSERT INTO products (id, name, description, origin, notes, price, image_url, stock_quantity)
            VALUES (@Id, 'Café Esgotado Teste', 'Descrição', 'Origem', 'Notas', 45.00, 'url', 0);
        ", new { Id = exhaustedProductId });

        var request = new CheckoutRequest(
            ProductId: exhaustedProductId,
            CustomerName: "Saul Santos",
            CustomerEmail: "saulmarinho@example.com.br"
        );

        // 2. Act
        var response = await _client.PostAsJsonAsync("/api/checkout", request);

        // 3. Assert - Resposta de erro de esgotamento específica (RF02)
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CheckoutErrorResponse>();
        Assert.NotNull(result);
        Assert.Equal("OUT_OF_STOCK", result.Code);
        Assert.Contains("Esgotado", result.Message, StringComparison.OrdinalIgnoreCase);

        // 4. Assert - Banco de dados intacto (sem estoque negativo)
        var stockAfter = await connection.ExecuteScalarAsync<int>(
            "SELECT stock_quantity FROM products WHERE id = @Id;", new { Id = exhaustedProductId });

        Assert.Equal(0, stockAfter);

        // Verifica que nenhum pedido confirmado foi inserido para este produto
        var ordersCount = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM orders WHERE product_id = @Id;", new { Id = exhaustedProductId });

        Assert.Equal(0, ordersCount);
    }

    [Fact]
    public async Task Checkout_PaymentRejected_CompensatesStock_AndRecordsReservationReleased()
    {
        // 1. Arrange - Produto Mantiqueira (id 2222...)
        var productId = Guid.Parse("22222222-2222-2222-2222-222222222222");

        await using var connection = await _factory.CreateDbConnectionAsync();
        var stockBefore = await connection.ExecuteScalarAsync<int>(
            "SELECT stock_quantity FROM products WHERE id = @Id;", new { Id = productId });

        // Nome com gatilho determinístico de recusa
        var request = new CheckoutRequest(
            ProductId: productId,
            CustomerName: "Saul Recusar Pagamento",
            CustomerEmail: "saulmarinho@recusado.com.br"
        );

        // 2. Act
        var response = await _client.PostAsJsonAsync("/api/checkout", request);

        // 3. Assert - Resposta HTTP 422 de recusa
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CheckoutErrorResponse>();
        Assert.NotNull(result);
        Assert.Equal("PAYMENT_REJECTED", result.Code);
        Assert.NotNull(result.OrderId);

        // 4. Assert - Compensação no PostgreSQL (RN06)
        var stockAfter = await connection.ExecuteScalarAsync<int>(
            "SELECT stock_quantity FROM products WHERE id = @Id;", new { Id = productId });

        // O estoque foi reservado e imediatamente devolvido na falha do gateway
        Assert.Equal(stockBefore, stockAfter);

        // O pedido no banco deve estar com status ReservationReleased e motivo de falha gravado
        var order = await connection.QuerySingleOrDefaultAsync<DbOrderRow>(
            "SELECT id, product_id, quantity, status, customer_name, customer_email, total_amount, failure_reason FROM orders WHERE id = @Id;", 
            new { Id = result.OrderId });

        Assert.NotNull(order);
        Assert.Equal("ReservationReleased", order.status);
        Assert.NotNull(order.failure_reason);
        Assert.Contains("Transação não autorizada", order.failure_reason);
    }

    [Fact]
    public async Task Checkout_InvalidRequest_EmptyFields_Returns400BadRequest()
    {
        // Arrange - Request inválida sem produto e sem comprador
        var request = new CheckoutRequest(
            ProductId: Guid.Empty,
            CustomerName: "",
            CustomerEmail: ""
        );

        // Act
        var response = await _client.PostAsJsonAsync("/api/checkout", request);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CheckoutErrorResponse>();
        Assert.NotNull(result);
        Assert.Equal("INVALID_REQUEST", result.Code);
    }

    private record DbOrderRow(
        Guid id,
        Guid product_id,
        int quantity,
        string status,
        string customer_name,
        string customer_email,
        decimal total_amount,
        string? failure_reason
    );
}
