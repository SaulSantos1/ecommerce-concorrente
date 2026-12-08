namespace Store.API.Endpoints;

using System.Text;
using Store.Domain.Entities;
using Store.Domain.Repositories;
using Store.Infrastructure.Reconciliation;

public record RunReconciliationCsvRequest(
    string CsvContent,
    string? FileName = "gateway_settlement.csv",
    DateTime? SettlementDate = null,
    List<Guid>? ScopedStoreOrderIds = null
);

public static class ReconciliationEndpoints
{
    public static void MapReconciliationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/reconciliation")
                       .WithTags("Reconciliation (Fatia 5 — Conciliação Diária por Arquivo / ETL)");

        group.MapGet("/reports", async (
            IReconciliationRepository repository,
            CancellationToken ct) =>
        {
            var reports = await repository.GetRecentReportsAsync(limit: 20, ct);
            return Results.Ok(reports);
        })
        .WithName("GetReconciliationReports")
        .WithSummary("Lista os relatórios de conciliação diária processados e suas pendências (RF05 / RN08)");

        group.MapGet("/reports/{id:guid}", async (
            Guid id,
            IReconciliationRepository repository,
            CancellationToken ct) =>
        {
            var report = await repository.GetByIdAsync(id, ct);
            return report is not null
                ? Results.Ok(report)
                : Results.NotFound(new { error = $"Relatório de conciliação {id} não encontrado." });
        })
        .WithName("GetReconciliationReportById")
        .WithSummary("Retorna o detalhamento de um relatório de conciliação e todos os seus registros classificados");

        group.MapPost("/import", async (
            RunReconciliationCsvRequest request,
            ReconciliationEtlService etlService,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.CsvContent))
            {
                return Results.BadRequest(new { error = "O conteúdo CSV do arquivo de conciliação é obrigatório." });
            }

            var report = await etlService.ProcessSettlementCsvAsync(
                csvContent: request.CsvContent,
                fileName: request.FileName ?? $"settlement_{DateTime.UtcNow:yyyyMMdd}.csv",
                settlementDate: request.SettlementDate,
                scopedStoreOrderIds: request.ScopedStoreOrderIds,
                cancellationToken: ct);

            return Results.Ok(report);
        })
        .WithName("ImportSettlementCsv")
        .WithSummary("Importa o arquivo diário CSV do gateway, executa o ETL e classifica nas 5 categorias de divergência de forma idempotente (OE5 / RF05 / RN08)");

        group.MapPost("/demo-scenario", async (
            IOrderRepository orderRepository,
            ReconciliationEtlService etlService,
            CancellationToken ct) =>
        {
            var productId = Guid.Parse("11111111-1111-1111-1111-111111111111");

            // 1. Criar pedido Conciliado (Matched: Confirmed R$ 48.00 == Approved R$ 48.00)
            var matchedOrder = Order.Create(productId, 48.00m, "Saul Santos (Conciliado)", "saulmarinho+matched@example.com.br", 1, "Pix", "tok_pix_instant");
            matchedOrder.ReserveStock();
            matchedOrder.ApprovePayment("tx_pix_matched_01");
            matchedOrder.Confirm();
            await orderRepository.CreateAsync(matchedOrder, ct);

            // 2. Criar pedido Ausente no Arquivo (MissingInFile: consta na loja como Confirmed, mas não veio no CSV do gateway)
            var missingInFileOrder = Order.Create(productId, 48.00m, "Saul Santos (Ausente no Arquivo)", "saulmarinho+missingfile@example.com.br", 1, "Card", "tok_card_visa");
            missingInFileOrder.ReserveStock();
            missingInFileOrder.ApprovePayment("tx_crd_missing_02");
            missingInFileOrder.Confirm();
            await orderRepository.CreateAsync(missingInFileOrder, ct);

            // 3. Criar pedido com Valor Divergente (AmountMismatch: Loja R$ 48.00 vs Gateway R$ 59.90)
            var amountMismatchOrder = Order.Create(productId, 48.00m, "Saul Santos (Valor Divergente)", "saulmarinho+amount@example.com.br", 1, "Card", "tok_card_visa");
            amountMismatchOrder.ReserveStock();
            amountMismatchOrder.ApprovePayment("tx_crd_amount_03");
            amountMismatchOrder.Confirm();
            await orderRepository.CreateAsync(amountMismatchOrder, ct);

            // 4. Criar pedido com Situação Divergente (StatusMismatch: Loja ReservationReleased vs Gateway Approved)
            var statusMismatchOrder = Order.Create(productId, 48.00m, "Saul Santos (Situação Divergente)", "saulmarinho+status@example.com.br", 1, "Boleto", "tok_boleto_br");
            statusMismatchOrder.ReserveStock();
            statusMismatchOrder.FailPayment("Reserva expirada na loja antes da compensação bancária.");
            statusMismatchOrder.ReleaseReservation();
            await orderRepository.CreateAsync(statusMismatchOrder, ct);

            // 5. ID de pedido Ausente na Base da Loja (MissingInStore: existe apenas no CSV do gateway)
            var missingInStoreOrderId = Guid.NewGuid();

            var csvBuilder = new StringBuilder();
            csvBuilder.AppendLine("TransactionId,OrderId,PaymentMethod,Amount,Status,ProcessedAt");
            csvBuilder.AppendLine($"tx_pix_matched_01,{matchedOrder.Id},Pix,48.00,Approved,{DateTimeOffset.UtcNow:O}");
            csvBuilder.AppendLine($"tx_crd_ghost_99,{missingInStoreOrderId},Card,52.00,Approved,{DateTimeOffset.UtcNow:O}");
            csvBuilder.AppendLine($"tx_crd_amount_03,{amountMismatchOrder.Id},Card,59.90,Approved,{DateTimeOffset.UtcNow:O}");
            csvBuilder.AppendLine($"tx_bol_status_04,{statusMismatchOrder.Id},Boleto,48.00,Approved,{DateTimeOffset.UtcNow:O}");

            var scopedStoreOrders = new List<Guid>
            {
                matchedOrder.Id,
                missingInFileOrder.Id,
                amountMismatchOrder.Id,
                statusMismatchOrder.Id
            };

            var report = await etlService.ProcessSettlementCsvAsync(
                csvContent: csvBuilder.ToString(),
                fileName: $"settlement_demo_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv",
                settlementDate: DateTime.UtcNow.Date,
                scopedStoreOrderIds: scopedStoreOrders,
                cancellationToken: ct);

            return Results.Ok(new
            {
                csvGenerated = csvBuilder.ToString(),
                scopedStoreOrderIds = scopedStoreOrders,
                report
            });
        })
        .WithName("RunReconciliationDemoScenario")
        .WithSummary("Gera um lote demonstrativo completo exercitando as 5 categorias do RF05 e a regra RN08");
    }
}
