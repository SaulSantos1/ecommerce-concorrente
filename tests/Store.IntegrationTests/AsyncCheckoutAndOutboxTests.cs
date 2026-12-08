using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Store.API.DTOs;
using Store.API.Endpoints;
using Store.Domain.Events;
using Store.Infrastructure.Messaging;
using Store.IntegrationTests.Fixtures;

namespace Store.IntegrationTests;

[Collection("StoreApiCollection")]
public class AsyncCheckoutAndOutboxTests
{
    private readonly HttpClient _client;
    private readonly StoreApiFactory _factory;

    public AsyncCheckoutAndOutboxTests(StoreApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task AsyncCheckout_PersistsOutbox_ProcessesInPartitionedQueue_AndConvergesToConfirmed()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 2,
            Name: "Microlote Outbox Async Test",
            Price: 55.00m
        ));

        // Act: enviar checkout assíncrono (Fatia 3)
        var checkoutRes = await _client.PostAsJsonAsync(
            "/api/checkout/async",
            new CheckoutRequest(productId, "Saul Santos", "saulmarinho@example.com.br"));

        // Assert imediato: 202 Accepted
        Assert.Equal(HttpStatusCode.Accepted, checkoutRes.StatusCode);
        var accepted = await checkoutRes.Content.ReadFromJsonAsync<CheckoutAcceptedResponse>();
        Assert.NotNull(accepted);
        Assert.NotEqual(Guid.Empty, accepted.OrderId);
        Assert.Equal("Created", accepted.Status);

        // Polling em GET /api/orders/{id} até estado terminal (RNF03 <= 3s)
        OrderStatusResponse? finalOrder = null;
        for (int i = 0; i < 30; i++)
        {
            finalOrder = await _client.GetFromJsonAsync<OrderStatusResponse>($"/api/orders/{accepted.OrderId}");
            if (finalOrder is { IsTerminal: true })
                break;
            await Task.Delay(50);
        }

        Assert.NotNull(finalOrder);
        Assert.True(finalOrder.IsTerminal);
        Assert.Equal("Confirmed", finalOrder.Status);
        Assert.Equal(4, finalOrder.Version);

        // Validar invariante no banco
        var audit = await _client.GetFromJsonAsync<StockInvariantAuditResponse>($"/api/diagnostics/invariant/{productId}?initialStock=2");
        Assert.NotNull(audit);
        Assert.Equal(1, audit.CurrentStock);
        Assert.Equal(1, audit.ConfirmedOrders);
        Assert.Equal(0, audit.UnprocessedOutboxMessages);
        Assert.True(audit.InvariantRN01Valid);
    }

    [Fact]
    public async Task AsyncCheckout_WithSameIdempotencyKey_UnderConcurrency_ReturnsSameOrder_AndReservesOnlyOneUnit_RN07()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 5,
            Name: "Microlote Idempotency RN07 Test",
            Price: 60.00m
        ));

        var idempotencyKey = $"idem-key-{Guid.NewGuid():N}";

        // Act: 5 requisições simultâneas com a MESMA Idempotency-Key (RN07 / RNF06)
        var tasks = Enumerable.Range(1, 5).Select(async _ =>
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/checkout/async")
            {
                Content = JsonContent.Create(new CheckoutRequest(productId, "Saul Santos", "saulmarinho@example.com.br"))
            };
            req.Headers.Add(CheckoutEndpoints.IdempotencyHeaderName, idempotencyKey);
            var res = await _client.SendAsync(req);
            var body = await res.Content.ReadFromJsonAsync<CheckoutAcceptedResponse>();
            return (res.StatusCode, Body: body!);
        });

        var responses = await Task.WhenAll(tasks);

        // Assert: todas retornam 202 Accepted e exatamente o MESMO OrderId
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        var distinctOrderIds = responses.Select(r => r.Body.OrderId).Distinct().ToList();
        Assert.Single(distinctOrderIds);

        var singleOrderId = distinctOrderIds[0];
        for (int i = 0; i < 30; i++)
        {
            var status = await _client.GetFromJsonAsync<OrderStatusResponse>($"/api/orders/{singleOrderId}");
            if (status is { IsTerminal: true }) break;
            await Task.Delay(50);
        }

        // Apenas 1 unidade deve ter sido consumida no banco!
        var audit = await _client.GetFromJsonAsync<StockInvariantAuditResponse>($"/api/diagnostics/invariant/{productId}?initialStock=5");
        Assert.NotNull(audit);
        Assert.Equal(4, audit.CurrentStock);
        Assert.Equal(1, audit.ConfirmedOrders);
        Assert.True(audit.InvariantRN01Valid);
    }

    [Fact]
    public async Task StockReservationProcessor_DiscardsDuplicateMessageAndStaleVersion_RN05_RNF06()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 3,
            Name: "Microlote Consumer Idempotency Test",
            Price: 52.00m
        ));

        var checkoutRes = await _client.PostAsJsonAsync(
            "/api/checkout/async",
            new CheckoutRequest(productId, "Saul Santos", "saulmarinho@example.com.br"));
        var accepted = await checkoutRes.Content.ReadFromJsonAsync<CheckoutAcceptedResponse>();
        Assert.NotNull(accepted);

        for (int i = 0; i < 30; i++)
        {
            var status = await _client.GetFromJsonAsync<OrderStatusResponse>($"/api/orders/{accepted.OrderId}");
            if (status is { IsTerminal: true }) break;
            await Task.Delay(50);
        }

        var processor = _factory.Services.GetRequiredService<StockReservationProcessor>();

        // Simular reentrega de evento com versão obsoleta (AggregateVersion = 1 quando o pedido já está na versão 4)
        var staleEvt = new OrderSubmittedEvent(
            MessageId: Guid.NewGuid(),
            OrderId: accepted.OrderId,
            ProductId: productId,
            AggregateVersion: 1,
            TotalAmount: 52.00m,
            CustomerName: "Saul Santos",
            CustomerEmail: "saulmarinho@example.com.br",
            CorrelationId: "corr-stale",
            SubmittedAt: DateTimeOffset.UtcNow
        );

        var outcome = await processor.ProcessOrderSubmittedAsync(staleEvt);
        Assert.Equal(ReservationProcessingOutcome.StaleEventDiscarded, outcome);

        // Estoque permanece em 2 (apenas 1 unidade consumida)
        var audit = await _client.GetFromJsonAsync<StockInvariantAuditResponse>($"/api/diagnostics/invariant/{productId}?initialStock=3");
        Assert.NotNull(audit);
        Assert.Equal(2, audit.CurrentStock);
        Assert.Equal(1, audit.ConfirmedOrders);
        Assert.True(audit.InvariantRN01Valid);
    }

    [Fact]
    public async Task PartitionedQueue_UnderHighConcurrency_SerializesReservations_AndPreservesInvariantRN01()
    {
        // Arrange: 5 unidades disputadas por 25 solicitações assíncronas simultâneas
        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 5,
            Name: "Microlote Partition Concurrency Test",
            Price: 70.00m
        ));

        // Act
        var tasks = Enumerable.Range(1, 25).Select(i =>
            _client.PostAsJsonAsync(
                "/api/checkout/async",
                new CheckoutRequest(productId, $"Saul Santos #{i}", $"saulmarinho+{i}@example.com.br")));

        var responses = await Task.WhenAll(tasks);
        Assert.All(responses, r => Assert.True(
            r.StatusCode == HttpStatusCode.Accepted || r.StatusCode == HttpStatusCode.UnprocessableEntity));

        // Aguardar esvaziamento da fila particionada e conclusão dos pagamentos em voo
        StockInvariantAuditResponse? audit = null;
        for (int i = 0; i < 40; i++)
        {
            audit = await _client.GetFromJsonAsync<StockInvariantAuditResponse>($"/api/diagnostics/invariant/{productId}?initialStock=5");
            if (audit is not null
                && audit.UnprocessedOutboxMessages == 0
                && audit.CreatedPendingOrders == 0
                && audit.ActiveStockReservedOrders == 0
                && audit.InFlightPayments == 0)
            {
                break;
            }
            await Task.Delay(50);
        }

        Assert.NotNull(audit);
        Assert.Equal(0, audit.CurrentStock);
        Assert.Equal(5, audit.ConfirmedOrders);
        Assert.Equal(0, audit.OversoldUnits);
        Assert.True(audit.InvariantRN01Valid);
    }
}
