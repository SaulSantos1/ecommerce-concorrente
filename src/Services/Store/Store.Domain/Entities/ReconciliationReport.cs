namespace Store.Domain.Entities;

public sealed class ReconciliationReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset SettlementDate { get; set; } = DateTimeOffset.UtcNow;
    public string FileName { get; set; } = string.Empty;
    public string FileHash { get; set; } = string.Empty;
    public int TotalFileRecords { get; set; }
    public int TotalStoreOrders { get; set; }
    public int MatchedCount { get; set; }
    public int MissingInStoreCount { get; set; }
    public int MissingInFileCount { get; set; }
    public int AmountMismatchCount { get; set; }
    public int StatusMismatchCount { get; set; }
    public int PendingDiscrepanciesCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public bool IsIdempotentReplay { get; set; }
    public List<ReconciliationItem> Items { get; set; } = new();
}

/// <summary>
/// Item individual resultante do cruzamento entre o arquivo diário do gateway e a base própria (RF05 / RN08).
/// Quando IsDiscrepancy = true, TreatmentStatus é "PendingReview" sem alteração automática de estado do pedido (RN08).
/// </summary>
public sealed class ReconciliationItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReportId { get; set; }
    public Guid? OrderId { get; set; }
    public string? TransactionId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string? StoreStatus { get; set; }
    public string? GatewayStatus { get; set; }
    public decimal? StoreAmount { get; set; }
    public decimal? GatewayAmount { get; set; }
    public bool IsDiscrepancy { get; set; }
    public string TreatmentStatus { get; set; } = "Resolved";
    public string Description { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
