namespace Store.Domain.Repositories;

using Store.Domain.Entities;

public interface IReconciliationRepository
{
    Task<ReconciliationReport?> GetByFileHashAsync(string fileHash, CancellationToken cancellationToken = default);
    Task<ReconciliationReport?> GetByIdAsync(Guid reportId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ReconciliationReport>> GetRecentReportsAsync(int limit = 10, CancellationToken cancellationToken = default);
    Task<(ReconciliationReport Report, bool CreatedNew)> SaveReportIdempotentAsync(
        ReconciliationReport report,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Order>> GetOrdersByIdsAsync(IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Order>> GetAllNonCreatedOrdersAsync(CancellationToken cancellationToken = default);
}
