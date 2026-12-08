namespace Store.Infrastructure.Repositories;

using Dapper;
using Store.Domain.Entities;
using Store.Domain.Repositories;
using Store.Infrastructure.Data;

public sealed class ReconciliationRepository : IReconciliationRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    static ReconciliationRepository()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public ReconciliationRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<ReconciliationReport?> GetByFileHashAsync(string fileHash, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var report = await conn.QuerySingleOrDefaultAsync<ReconciliationReport>(
            new CommandDefinition(
                "SELECT * FROM reconciliation_reports WHERE file_hash = @FileHash;",
                new { FileHash = fileHash },
                cancellationToken: cancellationToken));

        if (report is null) return null;

        var items = await conn.QueryAsync<ReconciliationItem>(
            new CommandDefinition(
                "SELECT * FROM reconciliation_items WHERE report_id = @ReportId ORDER BY created_at ASC, category ASC;",
                new { ReportId = report.Id },
                cancellationToken: cancellationToken));

        report.Items = items.AsList();
        report.IsIdempotentReplay = true;
        return report;
    }

    public async Task<ReconciliationReport?> GetByIdAsync(Guid reportId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var report = await conn.QuerySingleOrDefaultAsync<ReconciliationReport>(
            new CommandDefinition(
                "SELECT * FROM reconciliation_reports WHERE id = @Id;",
                new { Id = reportId },
                cancellationToken: cancellationToken));

        if (report is null) return null;

        var items = await conn.QueryAsync<ReconciliationItem>(
            new CommandDefinition(
                "SELECT * FROM reconciliation_items WHERE report_id = @ReportId ORDER BY created_at ASC, category ASC;",
                new { ReportId = report.Id },
                cancellationToken: cancellationToken));

        report.Items = items.AsList();
        return report;
    }

    public async Task<IReadOnlyList<ReconciliationReport>> GetRecentReportsAsync(int limit = 10, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var reports = (await conn.QueryAsync<ReconciliationReport>(
            new CommandDefinition(
                "SELECT * FROM reconciliation_reports ORDER BY created_at DESC LIMIT @Limit;",
                new { Limit = limit },
                cancellationToken: cancellationToken))).AsList();

        foreach (var report in reports)
        {
            var items = await conn.QueryAsync<ReconciliationItem>(
                new CommandDefinition(
                    "SELECT * FROM reconciliation_items WHERE report_id = @ReportId ORDER BY created_at ASC, category ASC;",
                    new { ReportId = report.Id },
                    cancellationToken: cancellationToken));
            report.Items = items.AsList();
        }

        return reports;
    }

    public async Task<(ReconciliationReport Report, bool CreatedNew)> SaveReportIdempotentAsync(
        ReconciliationReport report,
        CancellationToken cancellationToken = default)
    {
        var existing = await GetByFileHashAsync(report.FileHash, cancellationToken);
        if (existing is not null)
        {
            existing.IsIdempotentReplay = true;
            return (existing, false);
        }

        await using var conn = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        try
        {
            var inserted = await conn.ExecuteAsync(
                new CommandDefinition("""
                    INSERT INTO reconciliation_reports (
                        id, settlement_date, file_name, file_hash,
                        total_file_records, total_store_orders,
                        matched_count, missing_in_store_count, missing_in_file_count,
                        amount_mismatch_count, status_mismatch_count, pending_discrepancies_count,
                        created_at
                    )
                    VALUES (
                        @Id, @SettlementDate, @FileName, @FileHash,
                        @TotalFileRecords, @TotalStoreOrders,
                        @MatchedCount, @MissingInStoreCount, @MissingInFileCount,
                        @AmountMismatchCount, @StatusMismatchCount, @PendingDiscrepanciesCount,
                        @CreatedAt
                    )
                    ON CONFLICT (file_hash) DO NOTHING;
                """,
                report,
                tx,
                cancellationToken: cancellationToken));

            if (inserted == 0)
            {
                await tx.RollbackAsync(cancellationToken);
                var replay = await GetByFileHashAsync(report.FileHash, cancellationToken);
                return (replay!, false);
            }

            const string itemSql = """
                INSERT INTO reconciliation_items (
                    id, report_id, order_id, transaction_id, category,
                    store_status, gateway_status, store_amount, gateway_amount,
                    is_discrepancy, treatment_status, description, created_at
                )
                VALUES (
                    @Id, @ReportId, @OrderId, @TransactionId, @Category,
                    @StoreStatus, @GatewayStatus, @StoreAmount, @GatewayAmount,
                    @IsDiscrepancy, @TreatmentStatus, @Description, @CreatedAt
                );
            """;

            foreach (var item in report.Items)
            {
                item.ReportId = report.Id;
                await conn.ExecuteAsync(new CommandDefinition(itemSql, item, tx, cancellationToken: cancellationToken));
            }

            await tx.CommitAsync(cancellationToken);
            report.IsIdempotentReplay = false;
            return (report, true);
        }
        catch (Npgsql.PostgresException pgEx) when (pgEx.SqlState == "23505")
        {
            await tx.RollbackAsync(cancellationToken);
            var replay = await GetByFileHashAsync(report.FileHash, cancellationToken);
            return (replay!, false);
        }
    }

    public async Task<IReadOnlyList<Order>> GetOrdersByIdsAsync(
        IReadOnlyCollection<Guid> orderIds,
        CancellationToken cancellationToken = default)
    {
        if (orderIds.Count == 0) return Array.Empty<Order>();

        await using var conn = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var rows = await conn.QueryAsync<Order>(
            new CommandDefinition("""
                SELECT
                    id, product_id, quantity, total_amount, customer_name, customer_email,
                    payment_method, payment_token, gateway_charge_id,
                    status, failure_reason, version, reserved_at, reservation_expires_at,
                    created_at, updated_at
                FROM orders
                WHERE id = ANY(@Ids);
            """,
            new { Ids = orderIds.ToArray() },
            cancellationToken: cancellationToken));
        return rows.AsList();
    }

    public async Task<IReadOnlyList<Order>> GetAllNonCreatedOrdersAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var rows = await conn.QueryAsync<Order>(
            new CommandDefinition("""
                SELECT
                    id, product_id, quantity, total_amount, customer_name, customer_email,
                    payment_method, payment_token, gateway_charge_id,
                    status, failure_reason, version, reserved_at, reservation_expires_at,
                    created_at, updated_at
                FROM orders
                WHERE status <> 'RejectedOutOfStock'
                ORDER BY created_at ASC;
            """,
            cancellationToken: cancellationToken));
        return rows.AsList();
    }
}
