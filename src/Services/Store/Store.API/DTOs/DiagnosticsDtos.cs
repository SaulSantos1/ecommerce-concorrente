namespace Store.API.DTOs;

public record ResetProductStockRequest(
    Guid ProductId,
    int InitialStock,
    string? Name = null,
    decimal? Price = null
);

public record StockInvariantAuditResponse(
    Guid ProductId,
    string ProductName,
    int InitialStockReference,
    int CurrentStock,
    int ConfirmedOrders,
    int ActiveStockReservedOrders,
    int ReservationReleasedOrders,
    int RejectedOutOfStockOrders,
    int CreatedPendingOrders,
    int PaymentFailedOrders,
    int UnprocessedOutboxMessages,
    int InFlightPayments,
    int OversoldUnits,
    bool StockNeverNegative,
    bool InvariantRN01Valid,
    DateTimeOffset AuditedAt,
    string CircuitBreakerState = "Closed",
    long CircuitBreakerSuppressedCalls = 0,
    long DuplicateMessagesDiscarded = 0,
    long DeadLetterMessagesCount = 0
);

public record StoreMetricsSummaryResponse(
    long CatalogRequests,
    long CheckoutAttempts,
    long CheckoutConfirmed,
    long CheckoutOutOfStock,
    long CheckoutPaymentRejected,
    long ServerErrors,
    double ServerErrorRatePercent,
    double AvgCatalogDurationMs,
    double AvgCheckoutDurationMs,
    DateTimeOffset Timestamp,
    string CircuitBreakerState = "Closed",
    long CircuitBreakerSuppressedCalls = 0,
    long DuplicateEventsDiscarded = 0,
    long ExpiredReservationsCompensated = 0,
    long DeadLetterMessagesCount = 0
);

public record DidacticPacingRequest(int SlowMoDelayMs = 0);

public sealed class LiveOrderFlowItem
{
    public Guid OrderId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = "Card";
    public string PaymentToken { get; set; } = string.Empty;
    public string? GatewayChargeId { get; set; }
    public string Status { get; set; } = string.Empty;
    public int Version { get; set; }
    public int Partition { get; set; }
    public string? FailureReason { get; set; }
    public decimal TotalAmount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
