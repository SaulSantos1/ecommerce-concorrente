namespace Store.Infrastructure.Repositories;

using Dapper;
using Store.Domain.Entities;
using Store.Domain.Enums;
using Store.Domain.Repositories;
using Store.Infrastructure.Data;

public class OrderRepository : IOrderRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    static OrderRepository()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public OrderRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
    }

    public async Task CreateAsync(Order order, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO orders (
                id, 
                product_id, 
                quantity, 
                total_amount, 
                customer_name, 
                customer_email,
                payment_method,
                payment_token,
                gateway_charge_id,
                status, 
                failure_reason, 
                version,
                reserved_at,
                reservation_expires_at,
                created_at, 
                updated_at
            )
            VALUES (
                @Id, 
                @ProductId, 
                @Quantity, 
                @TotalAmount, 
                @CustomerName, 
                @CustomerEmail,
                @PaymentMethod,
                @PaymentToken,
                @GatewayChargeId,
                @Status, 
                @FailureReason, 
                @Version,
                @ReservedAt,
                @ReservationExpiresAt,
                @CreatedAt, 
                @UpdatedAt
            );
        """;

        var parameters = new
        {
            order.Id,
            order.ProductId,
            order.Quantity,
            order.TotalAmount,
            order.CustomerName,
            order.CustomerEmail,
            order.PaymentMethod,
            order.PaymentToken,
            order.GatewayChargeId,
            Status = order.Status.ToString(),
            order.FailureReason,
            order.Version,
            order.ReservedAt,
            order.ReservationExpiresAt,
            order.CreatedAt,
            order.UpdatedAt
        };

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: cancellationToken));
    }

    public async Task UpdateAsync(Order order, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE orders
            SET status = @Status,
                failure_reason = @FailureReason,
                gateway_charge_id = @GatewayChargeId,
                reserved_at = @ReservedAt,
                reservation_expires_at = @ReservationExpiresAt,
                version = @Version,
                updated_at = @UpdatedAt
            WHERE id = @Id;
        """;

        var parameters = new
        {
            order.Id,
            Status = order.Status.ToString(),
            order.FailureReason,
            order.GatewayChargeId,
            order.ReservedAt,
            order.ReservationExpiresAt,
            order.Version,
            order.UpdatedAt
        };

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: cancellationToken));
    }

    public async Task<Order?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT 
                id, 
                product_id, 
                quantity, 
                total_amount, 
                customer_name, 
                customer_email,
                payment_method,
                payment_token,
                gateway_charge_id,
                status, 
                failure_reason, 
                version,
                reserved_at,
                reservation_expires_at,
                created_at, 
                updated_at
            FROM orders
            WHERE id = @Id;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Order>(new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));
    }

    public async Task<(bool CreatedNewOrder, IdempotencyRecord? ExistingIdempotency)> CreateWithOutboxAsync(
        Order order,
        OutboxMessage outboxMessage,
        IdempotencyRecord? idempotencyRecord = null,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);

        if (idempotencyRecord is null || string.IsNullOrWhiteSpace(idempotencyRecord.Key))
        {
            const string singleRoundTripNoIdempSql = """
                INSERT INTO orders (
                    id, product_id, quantity, total_amount, customer_name, customer_email,
                    payment_method, payment_token, gateway_charge_id,
                    status, failure_reason, version, reserved_at, reservation_expires_at, created_at, updated_at
                )
                VALUES (
                    @OrderId, @ProductId, @Quantity, @TotalAmount, @CustomerName, @CustomerEmail,
                    @PaymentMethod, @PaymentToken, @GatewayChargeId,
                    @Status, @FailureReason, @Version, @ReservedAt, @ReservationExpiresAt, @CreatedAt, @UpdatedAt
                );
                INSERT INTO outbox_messages (
                    id, aggregate_id, aggregate_version, event_type, routing_key, payload, correlation_id, created_at
                )
                VALUES (
                    @OutboxId, @OrderId, @Version, @EventType, @RoutingKey, @Payload::jsonb, @CorrelationId, @CreatedAt
                );
            """;

            await connection.ExecuteAsync(new CommandDefinition(
                singleRoundTripNoIdempSql,
                new
                {
                    OrderId = order.Id,
                    order.ProductId,
                    order.Quantity,
                    order.TotalAmount,
                    order.CustomerName,
                    order.CustomerEmail,
                    order.PaymentMethod,
                    order.PaymentToken,
                    order.GatewayChargeId,
                    Status = order.Status.ToString(),
                    order.FailureReason,
                    order.Version,
                    order.ReservedAt,
                    order.ReservationExpiresAt,
                    order.CreatedAt,
                    order.UpdatedAt,
                    OutboxId = outboxMessage.Id,
                    outboxMessage.EventType,
                    outboxMessage.RoutingKey,
                    outboxMessage.Payload,
                    outboxMessage.CorrelationId
                },
                cancellationToken: cancellationToken));

            return (true, null);
        }

        // CTE atômico em 1 único round-trip SQL: verifica/insere idempotency_keys + orders + outbox_messages
        const string atomicCteSql = """
            WITH ins_order AS (
                INSERT INTO orders (
                    id, product_id, quantity, total_amount, customer_name, customer_email,
                    payment_method, payment_token, gateway_charge_id,
                    status, failure_reason, version, reserved_at, reservation_expires_at, created_at, updated_at
                )
                SELECT
                    @OrderId, @ProductId, @Quantity, @TotalAmount, @CustomerName, @CustomerEmail,
                    @PaymentMethod, @PaymentToken, @GatewayChargeId,
                    @Status, @FailureReason, @Version, @ReservedAt, @ReservationExpiresAt, @CreatedAt, @UpdatedAt
                WHERE NOT EXISTS (SELECT 1 FROM idempotency_keys WHERE key = @IdemKey)
                RETURNING id
            ),
            ins_idem AS (
                INSERT INTO idempotency_keys (
                    key, request_hash, order_id, status_code, response_payload, created_at
                )
                SELECT
                    @IdemKey, @RequestHash, id, @StatusCode, @ResponsePayload::jsonb, @CreatedAt
                FROM ins_order
                ON CONFLICT (key) DO NOTHING
                RETURNING order_id
            ),
            ins_outbox AS (
                INSERT INTO outbox_messages (
                    id, aggregate_id, aggregate_version, event_type, routing_key, payload, correlation_id, created_at
                )
                SELECT
                    @OutboxId, order_id, @Version, @EventType, @RoutingKey, @Payload::jsonb, @CorrelationId, @CreatedAt
                FROM ins_idem
            )
            SELECT COUNT(*)::int FROM ins_idem;
        """;

        try
        {
            var insertedCount = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                atomicCteSql,
                new
                {
                    OrderId = order.Id,
                    order.ProductId,
                    order.Quantity,
                    order.TotalAmount,
                    order.CustomerName,
                    order.CustomerEmail,
                    order.PaymentMethod,
                    order.PaymentToken,
                    order.GatewayChargeId,
                    Status = order.Status.ToString(),
                    order.FailureReason,
                    order.Version,
                    order.ReservedAt,
                    order.ReservationExpiresAt,
                    order.CreatedAt,
                    order.UpdatedAt,
                    IdemKey = idempotencyRecord.Key,
                    idempotencyRecord.RequestHash,
                    idempotencyRecord.StatusCode,
                    idempotencyRecord.ResponsePayload,
                    OutboxId = outboxMessage.Id,
                    outboxMessage.EventType,
                    outboxMessage.RoutingKey,
                    outboxMessage.Payload,
                    outboxMessage.CorrelationId
                },
                cancellationToken: cancellationToken));

            if (insertedCount > 0)
            {
                return (true, null);
            }

            await connection.ExecuteAsync(
                new CommandDefinition(
                    "DELETE FROM orders WHERE id = @OrderId AND NOT EXISTS (SELECT 1 FROM idempotency_keys WHERE order_id = @OrderId);",
                    new { OrderId = order.Id },
                    cancellationToken: cancellationToken));

            var existing = await GetIdempotencyRecordAsync(idempotencyRecord.Key, cancellationToken);
            return (false, existing);
        }
        catch (Npgsql.PostgresException pgEx) when (pgEx.SqlState == "23505")
        {
            var existing = await GetIdempotencyRecordAsync(idempotencyRecord.Key, cancellationToken);
            return (false, existing);
        }
    }

    public async Task<IdempotencyRecord?> GetIdempotencyRecordAsync(string key, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT key, request_hash, order_id, status_code, response_payload::text AS response_payload, created_at
            FROM idempotency_keys
            WHERE key = @Key;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<IdempotencyRecord>(
            new CommandDefinition(sql, new { Key = key }, cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<OutboxMessage>> FetchUnprocessedOutboxBatchAsync(int batchSize = 50, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT 
                id, 
                aggregate_id, 
                aggregate_version, 
                event_type, 
                routing_key, 
                payload::text AS payload, 
                correlation_id, 
                created_at, 
                processed_at, 
                error
            FROM outbox_messages
            WHERE processed_at IS NULL
            ORDER BY created_at ASC
            LIMIT @BatchSize;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<OutboxMessage>(
            new CommandDefinition(sql, new { BatchSize = batchSize }, cancellationToken: cancellationToken));
        return rows.AsList();
    }

    public async Task MarkOutboxProcessedAsync(Guid outboxId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE outbox_messages
            SET processed_at = NOW(),
                error = NULL
            WHERE id = @Id;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, new { Id = outboxId }, cancellationToken: cancellationToken));
    }

    public async Task MarkOutboxBatchProcessedAsync(IReadOnlyList<Guid> outboxIds, CancellationToken cancellationToken = default)
    {
        if (outboxIds.Count == 0) return;

        const string sql = """
            UPDATE outbox_messages
            SET processed_at = NOW(),
                error = NULL
            WHERE id = ANY(@Ids);
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, new { Ids = outboxIds.ToArray() }, cancellationToken: cancellationToken));
    }

    public async Task MarkOutboxFailedAsync(Guid outboxId, string error, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE outbox_messages
            SET error = @Error
            WHERE id = @Id;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, new { Id = outboxId, Error = error }, cancellationToken: cancellationToken));
    }

    public async Task<int> RejectRemainingCreatedOrdersWhenDepletedAsync(Guid productId, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE orders
            SET status = 'RejectedOutOfStock',
                failure_reason = 'Estoque esgotado para este microlote no momento do processamento da reserva.',
                version = version + 1,
                updated_at = NOW()
            WHERE product_id = @ProductId
              AND status = 'Created'
              AND (SELECT stock_quantity FROM products WHERE id = @ProductId) = 0;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));
    }

    public async Task<bool> TryRecordProcessedMessageAsync(
        Guid messageId,
        string consumerName,
        Guid aggregateId,
        int aggregateVersion,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO processed_messages (message_id, consumer_name, aggregate_id, aggregate_version, processed_at)
            VALUES (@MessageId, @ConsumerName, @AggregateId, @AggregateVersion, NOW())
            ON CONFLICT (message_id, consumer_name) DO NOTHING;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var affected = await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { MessageId = messageId, ConsumerName = consumerName, AggregateId = aggregateId, AggregateVersion = aggregateVersion },
            cancellationToken: cancellationToken));
        return affected > 0;
    }

    public async Task<IReadOnlyList<Order>> FetchExpiredReservedOrdersAsync(
        DateTimeOffset referenceNow,
        int batchSize = 50,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                id,
                product_id,
                quantity,
                total_amount,
                customer_name,
                customer_email,
                payment_method,
                payment_token,
                gateway_charge_id,
                status,
                failure_reason,
                version,
                reserved_at,
                reservation_expires_at,
                created_at,
                updated_at
            FROM orders
            WHERE status = 'StockReserved'
              AND reservation_expires_at IS NOT NULL
              AND reservation_expires_at <= @ReferenceNow
            ORDER BY reservation_expires_at ASC
            LIMIT @BatchSize;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<Order>(
            new CommandDefinition(sql, new { ReferenceNow = referenceNow, BatchSize = batchSize }, cancellationToken: cancellationToken));
        return rows.AsList();
    }

    public async Task<bool> TryConditionalExpireReservationAsync(
        Guid orderId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        // RF04: A compensação é condicional ao estado da reserva (status = 'StockReserved'),
        // atualizando o pedido para ReservationReleased e devolvendo +1 ao estoque na mesma CTE atômica.
        const string sql = """
            WITH expired_order AS (
                UPDATE orders
                SET status = 'ReservationReleased',
                    failure_reason = @Reason,
                    version = version + 2,
                    updated_at = NOW()
                WHERE id = @OrderId
                  AND status = 'StockReserved'
                RETURNING product_id
            ),
            restored_stock AS (
                UPDATE products
                SET stock_quantity = stock_quantity + 1,
                    updated_at = NOW()
                WHERE id IN (SELECT product_id FROM expired_order)
                RETURNING id
            )
            SELECT COUNT(*)::int FROM expired_order;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var count = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, new { OrderId = orderId, Reason = reason }, cancellationToken: cancellationToken));
        return count > 0;
    }

    public async Task<WebhookNotificationOutcome> TryApplyPaymentWebhookAtomicAsync(
        Guid notificationId,
        Guid orderId,
        bool approved,
        string transactionId,
        string? failureReason,
        int? eventAggregateVersion = null,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken);

        var order = await connection.QuerySingleOrDefaultAsync<Order>(
            new CommandDefinition("""
                SELECT
                    id, product_id, quantity, total_amount, customer_name, customer_email,
                    payment_method, payment_token, gateway_charge_id,
                    status, failure_reason, version, reserved_at, reservation_expires_at,
                    created_at, updated_at
                FROM orders
                WHERE id = @OrderId
                FOR UPDATE;
            """,
            new { OrderId = orderId },
            tx,
            cancellationToken: cancellationToken));

        if (order is null)
        {
            await tx.RollbackAsync(cancellationToken);
            return WebhookNotificationOutcome.OrderNotFound;
        }

        // 1. Verificar idempotência da notificação (RNF06 / RF03)
        var insertedMsg = await connection.ExecuteAsync(
            new CommandDefinition("""
                INSERT INTO processed_messages (message_id, consumer_name, aggregate_id, aggregate_version, processed_at)
                VALUES (@MessageId, 'PaymentWebhookEndpoint', @OrderId, @AggregateVersion, NOW())
                ON CONFLICT (message_id, consumer_name) DO NOTHING;
            """,
            new
            {
                MessageId = notificationId,
                OrderId = orderId,
                AggregateVersion = eventAggregateVersion ?? order.Version
            },
            tx,
            cancellationToken: cancellationToken));

        if (insertedMsg == 0)
        {
            await tx.RollbackAsync(cancellationToken);
            return WebhookNotificationOutcome.DuplicateIgnored;
        }

        // 2. Verificar versão obsoleta (RN05) ou estado fora de ordem (RF03: ex. reserva já expirada ou já confirmada)
        if ((eventAggregateVersion.HasValue && order.IsEventVersionStale(eventAggregateVersion.Value))
            || order.Status != OrderStatus.StockReserved)
        {
            await tx.CommitAsync(cancellationToken);
            return WebhookNotificationOutcome.OutOfOrderOrStaleDiscarded;
        }

        if (approved)
        {
            order.ApprovePayment(transactionId);
            order.Confirm();

            await connection.ExecuteAsync(
                new CommandDefinition("""
                    UPDATE orders
                    SET status = @Status,
                        gateway_charge_id = COALESCE(@GatewayChargeId, gateway_charge_id),
                        version = @Version,
                        updated_at = @UpdatedAt
                    WHERE id = @Id;
                """,
                new
                {
                    order.Id,
                    Status = order.Status.ToString(),
                    order.GatewayChargeId,
                    order.Version,
                    order.UpdatedAt
                },
                tx,
                cancellationToken: cancellationToken));

            await tx.CommitAsync(cancellationToken);
            return WebhookNotificationOutcome.Confirmed;
        }
        else
        {
            var reason = string.IsNullOrWhiteSpace(failureReason)
                ? "Pagamento recusado ou estornado via notificação do gateway (RN06)."
                : failureReason;

            order.FailPayment(reason);
            order.ReleaseReservation();

            await connection.ExecuteAsync(
                new CommandDefinition("""
                    UPDATE orders
                    SET status = @Status,
                        failure_reason = @FailureReason,
                        gateway_charge_id = COALESCE(@GatewayChargeId, gateway_charge_id),
                        version = @Version,
                        updated_at = @UpdatedAt
                    WHERE id = @Id;

                    UPDATE products
                    SET stock_quantity = stock_quantity + 1,
                        updated_at = NOW()
                    WHERE id = @ProductId;
                """,
                new
                {
                    order.Id,
                    order.ProductId,
                    Status = order.Status.ToString(),
                    order.FailureReason,
                    GatewayChargeId = string.IsNullOrWhiteSpace(transactionId) ? order.GatewayChargeId : transactionId,
                    order.Version,
                    order.UpdatedAt
                },
                tx,
                cancellationToken: cancellationToken));

            await tx.CommitAsync(cancellationToken);
            return WebhookNotificationOutcome.RejectedAndCompensated;
        }
    }

    public async Task RecordDeadLetterMessageAsync(DeadLetterMessage message, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO dead_letter_messages (
                id, message_id, event_type, routing_key, aggregate_id,
                payload, failure_reason, exception_type, retry_count, created_at
            )
            VALUES (
                @Id, @MessageId, @EventType, @RoutingKey, @AggregateId,
                @Payload::jsonb, @FailureReason, @ExceptionType, @RetryCount, @CreatedAt
            );
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, message, cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<DeadLetterMessage>> GetDeadLetterMessagesAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                id, message_id, event_type, routing_key, aggregate_id,
                payload::text AS payload, failure_reason, exception_type, retry_count, created_at
            FROM dead_letter_messages
            ORDER BY created_at DESC;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<DeadLetterMessage>(new CommandDefinition(sql, cancellationToken: cancellationToken));
        return rows.AsList();
    }
}
