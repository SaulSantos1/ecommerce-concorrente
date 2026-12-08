namespace Store.Infrastructure.Coordination;

using Dapper;
using Store.Domain.Entities;
using Store.Infrastructure.Data;

/// <summary>
/// OE6 / RNF12: Coordenador distribuído para operação com múltiplas instâncias da Store.API:
/// 1. Regime de Reivindicação Concorrente (Work Claiming via FOR UPDATE SKIP LOCKED) para o Transactional Outbox;
/// 2. Regime de Tarefa Única (Leader Election via PostgreSQL Advisory Lock pg_try_advisory_lock) para jobs periódicos.
/// </summary>
public sealed class PostgresDistributedCoordinator
{
    public const long ExpirationWorkerAdvisoryLockKey = 88442211L;

    private readonly IDbConnectionFactory _connectionFactory;

    public PostgresDistributedCoordinator(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <summary>
    /// Reivindica atomicamente um lote de mensagens não processadas do Outbox usando FOR UPDATE SKIP LOCKED,
    /// marcando-as como processadas na mesma transação para que duas instâncias concorrentes jamais recebam
    /// a mesma mensagem (OE6 / RNF12).
    /// </summary>
    public async Task<IReadOnlyList<OutboxMessage>> ClaimAndMarkOutboxBatchAsync(
        int batchSize = 100,
        string? routingKeyFilter = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            WITH claimed AS (
                SELECT id
                FROM outbox_messages
                WHERE processed_at IS NULL
                  AND (@RoutingKeyFilter IS NULL OR routing_key = @RoutingKeyFilter)
                ORDER BY created_at ASC
                LIMIT @BatchSize
                FOR UPDATE SKIP LOCKED
            )
            UPDATE outbox_messages o
            SET processed_at = NOW(),
                error = NULL
            FROM claimed c
            WHERE o.id = c.id
            RETURNING
                o.id,
                o.aggregate_id,
                o.aggregate_version,
                o.event_type,
                o.routing_key,
                o.payload::text AS payload,
                o.correlation_id,
                o.created_at,
                o.processed_at,
                o.error;
        """;

        await using var conn = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var claimed = await conn.QueryAsync<OutboxMessage>(
            new CommandDefinition(sql, new { BatchSize = batchSize, RoutingKeyFilter = routingKeyFilter }, cancellationToken: cancellationToken));
        return claimed.AsList();
    }

    /// <summary>
    /// Executa uma tarefa periódica única somente se conseguir adquirir o Advisory Lock de sessão no PostgreSQL.
    /// Se outra réplica já detiver o lock, retorna (Acquired: false, Result: 0) imediatamente sem contenção (OE6 / RNF12).
    /// </summary>
    public async Task<(bool LockAcquired, int Result)> TryExecuteWithAdvisoryLockAsync(
        long lockKey,
        Func<CancellationToken, Task<int>> action,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);

        var acquired = await conn.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                "SELECT pg_try_advisory_lock(@Key);",
                new { Key = lockKey },
                cancellationToken: cancellationToken));

        if (!acquired)
        {
            return (false, 0);
        }

        try
        {
            var result = await action(cancellationToken);
            return (true, result);
        }
        finally
        {
            try
            {
                await conn.ExecuteScalarAsync<bool>(
                    new CommandDefinition(
                        "SELECT pg_advisory_unlock(@Key);",
                        new { Key = lockKey },
                        cancellationToken: CancellationToken.None));
            }
            catch
            {
                // A conexão será fechada pelo await using, liberando qualquer advisory lock remanescente
            }
        }
    }
}
