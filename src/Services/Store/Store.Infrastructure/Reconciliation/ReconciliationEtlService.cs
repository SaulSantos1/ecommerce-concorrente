namespace Store.Infrastructure.Reconciliation;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Store.Domain.Entities;
using Store.Domain.Enums;
using Store.Domain.Repositories;

public record GatewaySettlementRecord(
    string TransactionId,
    Guid OrderId,
    string PaymentMethod,
    decimal Amount,
    string GatewayStatus,
    DateTimeOffset ProcessedAt
);

/// <summary>
/// OE5 / RF05 / RN08: Serviço de Extração, Transformação e Carga (ETL) para conciliação diária por arquivo.
/// - Extrai registros do arquivo CSV diário do gateway e os pedidos correspondentes na base própria;
/// - Classifica 100% dos registros nas 5 categorias do RF05:
///   Matched, MissingInStore, MissingInFile, AmountMismatch e StatusMismatch;
/// - Gera pendências para tratamento ("PendingReview") em todas as divergências SEM alterar automaticamente
///   o estado dos pedidos nem o estoque (RN08);
/// - Garante idempotência no reprocessamento do mesmo arquivo via hash SHA-256 (RF05 / RNF06).
/// </summary>
public sealed class ReconciliationEtlService
{
    private readonly IReconciliationRepository _reconciliationRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly ILogger<ReconciliationEtlService> _logger;

    public ReconciliationEtlService(
        IReconciliationRepository reconciliationRepository,
        IOrderRepository orderRepository,
        ILogger<ReconciliationEtlService> logger)
    {
        _reconciliationRepository = reconciliationRepository;
        _orderRepository = orderRepository;
        _logger = logger;
    }

    public async Task<ReconciliationReport> ProcessSettlementCsvAsync(
        string csvContent,
        string fileName = "gateway_settlement.csv",
        DateTime? settlementDate = null,
        IReadOnlyCollection<Guid>? scopedStoreOrderIds = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(csvContent))
        {
            throw new ArgumentException("O conteúdo do arquivo de conciliação não pode ser vazio.", nameof(csvContent));
        }

        // 1. Verificar idempotência pelo hash SHA-256 do arquivo normalizado (RF05 / RNF06)
        var normalizedContent = csvContent.Replace("\r\n", "\n").Trim();
        var fileHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedContent)));

        var existingReport = await _reconciliationRepository.GetByFileHashAsync(fileHash, cancellationToken);
        if (existingReport is not null)
        {
            _logger.LogInformation(
                "Arquivo de conciliação {FileName} (Hash={FileHash}) já processado anteriormente. Retornando relatório existente de forma idempotente (RF05).",
                fileName, fileHash);
            return existingReport;
        }

        // 2. EXTRACT: Parsear o CSV do gateway e buscar os pedidos na base própria
        var fileRecords = ParseGatewayCsv(normalizedContent);
        var fileByOrderId = fileRecords.ToDictionary(r => r.OrderId, r => r);

        IReadOnlyList<Order> storeOrders;
        if (scopedStoreOrderIds is { Count: > 0 })
        {
            storeOrders = await _reconciliationRepository.GetOrdersByIdsAsync(scopedStoreOrderIds, cancellationToken);
        }
        else
        {
            var allStoreOrders = await _reconciliationRepository.GetAllNonCreatedOrdersAsync(cancellationToken);
            // Incluir tanto os pedidos referenciados no arquivo quanto os pedidos da base
            storeOrders = allStoreOrders;
        }

        var storeByOrderId = storeOrders.ToDictionary(o => o.Id, o => o);
        var allOrderIds = fileByOrderId.Keys.Union(storeByOrderId.Keys).ToList();

        var report = new ReconciliationReport
        {
            Id = Guid.NewGuid(),
            SettlementDate = settlementDate.HasValue
                ? new DateTimeOffset(DateTime.SpecifyKind(settlementDate.Value.Date, DateTimeKind.Utc))
                : DateTimeOffset.UtcNow,
            FileName = string.IsNullOrWhiteSpace(fileName) ? "gateway_settlement.csv" : fileName.Trim(),
            FileHash = fileHash,
            TotalFileRecords = fileRecords.Count,
            TotalStoreOrders = storeOrders.Count,
            CreatedAt = DateTimeOffset.UtcNow
        };

        // 3. TRANSFORM: Cruzar cada registro e classificar nas 5 categorias previstas (RF05)
        foreach (var orderId in allOrderIds)
        {
            var inFile = fileByOrderId.TryGetValue(orderId, out var fileRec);
            var inStore = storeByOrderId.TryGetValue(orderId, out var storeOrder);

            if (inFile && !inStore)
            {
                // Categoria 2: Ausente na base (MissingInStore)
                report.MissingInStoreCount++;
                report.PendingDiscrepanciesCount++;
                report.Items.Add(new ReconciliationItem
                {
                    Id = Guid.NewGuid(),
                    ReportId = report.Id,
                    OrderId = orderId,
                    TransactionId = fileRec!.TransactionId,
                    Category = nameof(ReconciliationCategory.MissingInStore),
                    StoreStatus = null,
                    GatewayStatus = fileRec.GatewayStatus,
                    StoreAmount = null,
                    GatewayAmount = fileRec.Amount,
                    IsDiscrepancy = true,
                    TreatmentStatus = "PendingReview", // RN08: gera pendência sem alterar estado
                    Description = $"Transação {fileRec.TransactionId} consta no arquivo do gateway ({fileRec.GatewayStatus}, R$ {fileRec.Amount:F2}), mas o pedido {orderId} está ausente na base da loja (RN08)."
                });
                continue;
            }

            if (!inFile && inStore)
            {
                // Categoria 3: Ausente no arquivo (MissingInFile)
                report.MissingInFileCount++;
                report.PendingDiscrepanciesCount++;
                report.Items.Add(new ReconciliationItem
                {
                    Id = Guid.NewGuid(),
                    ReportId = report.Id,
                    OrderId = orderId,
                    TransactionId = storeOrder!.GatewayChargeId,
                    Category = nameof(ReconciliationCategory.MissingInFile),
                    StoreStatus = storeOrder.Status.ToString(),
                    GatewayStatus = null,
                    StoreAmount = storeOrder.TotalAmount,
                    GatewayAmount = null,
                    IsDiscrepancy = true,
                    TreatmentStatus = "PendingReview", // RN08
                    Description = $"Pedido {orderId} consta na base da loja ({storeOrder.Status}, R$ {storeOrder.TotalAmount:F2}), mas está ausente no arquivo diário do gateway (RN08)."
                });
                continue;
            }

            // Registro existe em ambos: verificar valor (AmountMismatch) e situação (StatusMismatch)
            if (decimal.Round(storeOrder!.TotalAmount, 2) != decimal.Round(fileRec!.Amount, 2))
            {
                // Categoria 4: Valor divergente (AmountMismatch)
                report.AmountMismatchCount++;
                report.PendingDiscrepanciesCount++;
                report.Items.Add(new ReconciliationItem
                {
                    Id = Guid.NewGuid(),
                    ReportId = report.Id,
                    OrderId = orderId,
                    TransactionId = fileRec.TransactionId,
                    Category = nameof(ReconciliationCategory.AmountMismatch),
                    StoreStatus = storeOrder.Status.ToString(),
                    GatewayStatus = fileRec.GatewayStatus,
                    StoreAmount = storeOrder.TotalAmount,
                    GatewayAmount = fileRec.Amount,
                    IsDiscrepancy = true,
                    TreatmentStatus = "PendingReview", // RN08
                    Description = $"Divergência de valor no pedido {orderId}: Loja R$ {storeOrder.TotalAmount:F2} vs. Gateway R$ {fileRec.Amount:F2} (RN08)."
                });
                continue;
            }

            if (!AreStatusesCompatible(storeOrder.Status, fileRec.GatewayStatus))
            {
                // Categoria 5: Situação divergente (StatusMismatch)
                report.StatusMismatchCount++;
                report.PendingDiscrepanciesCount++;
                report.Items.Add(new ReconciliationItem
                {
                    Id = Guid.NewGuid(),
                    ReportId = report.Id,
                    OrderId = orderId,
                    TransactionId = fileRec.TransactionId,
                    Category = nameof(ReconciliationCategory.StatusMismatch),
                    StoreStatus = storeOrder.Status.ToString(),
                    GatewayStatus = fileRec.GatewayStatus,
                    StoreAmount = storeOrder.TotalAmount,
                    GatewayAmount = fileRec.Amount,
                    IsDiscrepancy = true,
                    TreatmentStatus = "PendingReview", // RN08: sem alteração automática de estado!
                    Description = $"Divergência de situação no pedido {orderId}: Loja='{storeOrder.Status}' vs. Gateway='{fileRec.GatewayStatus}'. Pendência aberta sem alterar estado automaticamente (RN08)."
                });
                continue;
            }

            // Categoria 1: Conciliado (Matched)
            report.MatchedCount++;
            report.Items.Add(new ReconciliationItem
            {
                Id = Guid.NewGuid(),
                ReportId = report.Id,
                OrderId = orderId,
                TransactionId = fileRec.TransactionId,
                Category = nameof(ReconciliationCategory.Matched),
                StoreStatus = storeOrder.Status.ToString(),
                GatewayStatus = fileRec.GatewayStatus,
                StoreAmount = storeOrder.TotalAmount,
                GatewayAmount = fileRec.Amount,
                IsDiscrepancy = false,
                TreatmentStatus = "Resolved",
                Description = $"Registro conciliado com sucesso (Loja='{storeOrder.Status}', Gateway='{fileRec.GatewayStatus}', R$ {storeOrder.TotalAmount:F2})."
            });
        }

        // 4. LOAD: Persistir relatório e itens de forma idempotente (RF05 / RN08)
        var (savedReport, _) = await _reconciliationRepository.SaveReportIdempotentAsync(report, cancellationToken);
        return savedReport;
    }

    public static List<GatewaySettlementRecord> ParseGatewayCsv(string csvContent)
    {
        var results = new List<GatewaySettlementRecord>();
        var lines = csvContent.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var line in lines)
        {
            if (line.StartsWith("TransactionId", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("#", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = line.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length < 5) continue;

            var txId = parts[0];
            if (!Guid.TryParse(parts[1], out var orderId)) continue;
            var method = parts[2];
            if (!decimal.TryParse(parts[3], NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)) continue;
            var status = parts[4];
            var processedAt = parts.Length >= 6 && DateTimeOffset.TryParse(parts[5], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt)
                ? dt
                : DateTimeOffset.UtcNow;

            results.Add(new GatewaySettlementRecord(txId, orderId, method, amount, status, processedAt));
        }

        return results;
    }

    private static bool AreStatusesCompatible(OrderStatus storeStatus, string gatewayStatus)
    {
        var gw = gatewayStatus.Trim().ToLowerInvariant();
        return storeStatus switch
        {
            OrderStatus.Confirmed => gw is "approved" or "paid" or "confirmed" or "settled",
            OrderStatus.ReservationReleased or OrderStatus.PaymentFailed => gw is "rejected" or "cancelled" or "failed" or "expired" or "refunded",
            OrderStatus.StockReserved => gw is "pending" or "authorized",
            _ => false
        };
    }
}
