using System.Net;
using System.Net.Http.Json;
using Store.API.DTOs;
using Store.API.Instrumentation;
using Store.IntegrationTests.Fixtures;

namespace Store.IntegrationTests;

[Collection("StoreApiCollection")]
public class DiagnosticsAndInstrumentationTests
{
    private readonly HttpClient _client;

    public DiagnosticsAndInstrumentationTests(StoreApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task CorrelationIdMiddleware_EchoesProvidedCorrelationId_AndGeneratesWhenAbsent()
    {
        // Arrange
        var customCorrelationId = "test-corr-f2-001";
        using var reqWithHeader = new HttpRequestMessage(HttpMethod.Get, "/api/catalog");
        reqWithHeader.Headers.Add(CorrelationIdMiddleware.HeaderName, customCorrelationId);

        // Act
        using var resWithHeader = await _client.SendAsync(reqWithHeader);
        using var resWithoutHeader = await _client.GetAsync("/api/catalog");

        // Assert
        Assert.Equal(HttpStatusCode.OK, resWithHeader.StatusCode);
        Assert.True(resWithHeader.Headers.TryGetValues(CorrelationIdMiddleware.HeaderName, out var echoedValues));
        Assert.Equal(customCorrelationId, echoedValues.Single());

        Assert.Equal(HttpStatusCode.OK, resWithoutHeader.StatusCode);
        Assert.True(resWithoutHeader.Headers.TryGetValues(CorrelationIdMiddleware.HeaderName, out var generatedValues));
        Assert.False(string.IsNullOrWhiteSpace(generatedValues.Single()));
    }

    [Fact]
    public async Task ResetProduct_And_AuditStockInvariant_VerifiesRN01AndMetricsCorrectly()
    {
        // Arrange: preparar um lote de 3 unidades via endpoint de setup do k6
        var productId = Guid.NewGuid();
        var resetRequest = new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 3,
            Name: "Microlote Diagnóstico Fatia 2",
            Price: 64.00m
        );

        var resetResponse = await _client.PostAsJsonAsync("/api/diagnostics/reset-product", resetRequest);
        Assert.Equal(HttpStatusCode.OK, resetResponse.StatusCode);

        // Act: 2 compras aprovadas + 1 compra recusada no pagamento + 2 compras adicionais (1 aprova, 1 esgota)
        var r1 = await _client.PostAsJsonAsync("/api/checkout", new CheckoutRequest(productId, "Saul Santos", "saulmarinho@example.com.br"));
        var r2 = await _client.PostAsJsonAsync("/api/checkout", new CheckoutRequest(productId, "Saul Santos", "saulmarinho@example.com.br"));
        var rFail = await _client.PostAsJsonAsync("/api/checkout", new CheckoutRequest(productId, "Saul Santos Recusa", "recusa@example.com.br"));
        var r3 = await _client.PostAsJsonAsync("/api/checkout", new CheckoutRequest(productId, "Saul Santos", "saulmarinho@example.com.br"));
        var rOos = await _client.PostAsJsonAsync("/api/checkout", new CheckoutRequest(productId, "Saul Santos", "saulmarinho@example.com.br"));

        // Assert status HTTP individuais
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rFail.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r3.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rOos.StatusCode);

        // Auditar invariante RN01 pelo endpoint que o teardown() do k6 consome
        var auditResponse = await _client.GetFromJsonAsync<StockInvariantAuditResponse>($"/api/diagnostics/invariant/{productId}?initialStock=3");
        Assert.NotNull(auditResponse);
        Assert.Equal(3, auditResponse.InitialStockReference);
        Assert.Equal(0, auditResponse.CurrentStock);
        Assert.Equal(3, auditResponse.ConfirmedOrders);
        Assert.Equal(1, auditResponse.ReservationReleasedOrders);
        Assert.Equal(0, auditResponse.OversoldUnits);
        Assert.True(auditResponse.StockNeverNegative);
        Assert.True(auditResponse.InvariantRN01Valid);

        // Verificar snapshot de métricas
        var metrics = await _client.GetFromJsonAsync<StoreMetricsSummaryResponse>("/api/diagnostics/metrics");
        Assert.NotNull(metrics);
        Assert.True(metrics.CheckoutAttempts >= 5);
        Assert.True(metrics.CheckoutConfirmed >= 3);
        Assert.True(metrics.CheckoutPaymentRejected >= 1);
        Assert.True(metrics.CheckoutOutOfStock >= 1);
        Assert.Equal(0, metrics.ServerErrors);
    }
}
