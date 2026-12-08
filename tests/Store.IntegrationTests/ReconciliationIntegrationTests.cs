using System.Net;
using System.Net.Http.Json;
using System.Text;
using Store.API.DTOs;
using Store.API.Endpoints;
using Store.Domain.Entities;
using Store.Domain.Enums;
using Store.IntegrationTests.Fixtures;

namespace Store.IntegrationTests;

/// <summary>
/// Fatia 5 (Semana 12): Testes de integração validando o processo de conciliação diária por arquivo (ETL)
/// nas 5 categorias do RF05, a regra RN08 (pendência sem alteração automática de estado) e a idempotência
/// no reprocessamento do mesmo arquivo (RF05 / RNF06).
/// </summary>
[Collection("StoreApiCollection")]
public class ReconciliationIntegrationTests
{
    private readonly HttpClient _client;

    public ReconciliationIntegrationTests(StoreApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task ReconciliationEtl_ClassifiesAll5Categories_PreservesOrderStatuses_RN08_And_IsIdempotentOnReprocess_RF05()
    {
        // Arrange: preparar um produto com 5 unidades e criar os pedidos de referência
        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 5,
            Name: "Microlote Conciliação ETL Test",
            Price: 50.00m
        ));

        // 1. Pedido Confirmed (para ser Conciliado / Matched)
        var orderMatched = await CreateConfirmedOrderSyncAsync(productId, "Saul Matched", "matched@example.com.br");
        // 2. Pedido Confirmed (para ficar Ausente no Arquivo / MissingInFile)
        var orderMissingInFile = await CreateConfirmedOrderSyncAsync(productId, "Saul MissingFile", "missingfile@example.com.br");
        // 3. Pedido Confirmed R$ 50.00 (para ter Valor Divergente / AmountMismatch no arquivo: R$ 75.00)
        var orderAmountMismatch = await CreateConfirmedOrderSyncAsync(productId, "Saul AmountMismatch", "amount@example.com.br");
        // 4. Pedido Recusado / ReservationReleased na loja (para ter Situação Divergente / StatusMismatch no arquivo: Approved)
        var rejRes = await _client.PostAsJsonAsync("/api/checkout/sync", new CheckoutRequest(
            ProductId: productId,
            CustomerName: "Saul Recusa",
            CustomerEmail: "recusa_reconcil@example.com.br"
        ));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejRes.StatusCode);
        var rejError = await rejRes.Content.ReadFromJsonAsync<CheckoutErrorResponse>();
        Assert.NotNull(rejError?.OrderId);
        var orderStatusMismatchId = rejError!.OrderId!.Value;

        // 5. Pedido fantasma que existe apenas no arquivo do gateway (Ausente na Base / MissingInStore)
        var ghostOrderId = Guid.NewGuid();

        var csv = new StringBuilder();
        csv.AppendLine("TransactionId,OrderId,PaymentMethod,Amount,Status,ProcessedAt");
        csv.AppendLine($"tx_match_01,{orderMatched.OrderId},Card,50.00,Approved,{DateTimeOffset.UtcNow:O}");
        csv.AppendLine($"tx_ghost_02,{ghostOrderId},Pix,50.00,Approved,{DateTimeOffset.UtcNow:O}");
        csv.AppendLine($"tx_amt_03,{orderAmountMismatch.OrderId},Card,75.00,Approved,{DateTimeOffset.UtcNow:O}");
        csv.AppendLine($"tx_stat_04,{orderStatusMismatchId},Boleto,50.00,Approved,{DateTimeOffset.UtcNow:O}");

        var scopedIds = new List<Guid>
        {
            orderMatched.OrderId,
            orderMissingInFile.OrderId,
            orderAmountMismatch.OrderId,
            orderStatusMismatchId
        };

        var importReq = new RunReconciliationCsvRequest(
            CsvContent: csv.ToString(),
            FileName: "settlement_test_all_5_categories.csv",
            SettlementDate: DateTime.UtcNow.Date,
            ScopedStoreOrderIds: scopedIds
        );

        // Act 1: Importar arquivo CSV pela 1ª vez
        var importRes = await _client.PostAsJsonAsync("/api/reconciliation/import", importReq);
        Assert.Equal(HttpStatusCode.OK, importRes.StatusCode);
        var report1 = await importRes.Content.ReadFromJsonAsync<ReconciliationReport>();

        // Assert 1: Verificar classificação exata nas 5 categorias do RF05
        Assert.NotNull(report1);
        Assert.False(report1.IsIdempotentReplay);
        Assert.Equal(4, report1.TotalFileRecords);
        Assert.Equal(4, report1.TotalStoreOrders);
        Assert.Equal(1, report1.MatchedCount);
        Assert.Equal(1, report1.MissingInStoreCount);
        Assert.Equal(1, report1.MissingInFileCount);
        Assert.Equal(1, report1.AmountMismatchCount);
        Assert.Equal(1, report1.StatusMismatchCount);
        Assert.Equal(4, report1.PendingDiscrepanciesCount);
        Assert.Equal(5, report1.Items.Count);

        // RN08: Verificar que as 4 divergências geraram pendência ("PendingReview") SEM alterar automaticamente o status dos pedidos!
        Assert.Equal(4, report1.Items.Count(i => i.IsDiscrepancy && i.TreatmentStatus == "PendingReview"));

        var statusMismatchOrderAfterEtl = await _client.GetFromJsonAsync<OrderStatusResponse>($"/api/orders/{orderStatusMismatchId}");
        Assert.NotNull(statusMismatchOrderAfterEtl);
        Assert.Equal("ReservationReleased", statusMismatchOrderAfterEtl.Status); // RN08: Não foi alterado automaticamente para Confirmed!

        var missingInFileOrderAfterEtl = await _client.GetFromJsonAsync<OrderStatusResponse>($"/api/orders/{orderMissingInFile.OrderId}");
        Assert.NotNull(missingInFileOrderAfterEtl);
        Assert.Equal("Confirmed", missingInFileOrderAfterEtl.Status); // RN08: Permanece Confirmed!

        // Act 2: Reprocessar exatamente o MESMO arquivo CSV (RF05 / RNF06)
        var reprocessRes = await _client.PostAsJsonAsync("/api/reconciliation/import", importReq);
        Assert.Equal(HttpStatusCode.OK, reprocessRes.StatusCode);
        var report2 = await reprocessRes.Content.ReadFromJsonAsync<ReconciliationReport>();

        // Assert 2: Mesmo ID de relatório, IsIdempotentReplay = true e nenhuma duplicação de registros!
        Assert.NotNull(report2);
        Assert.True(report2.IsIdempotentReplay);
        Assert.Equal(report1.Id, report2.Id);
        Assert.Equal(5, report2.Items.Count);
    }

    private async Task<CheckoutSuccessResponse> CreateConfirmedOrderSyncAsync(Guid productId, string name, string email)
    {
        var res = await _client.PostAsJsonAsync("/api/checkout/sync", new CheckoutRequest(productId, name, email));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<CheckoutSuccessResponse>();
        return body!;
    }
}
