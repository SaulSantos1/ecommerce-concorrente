namespace Store.API.Endpoints;

using System.Collections.Concurrent;
using Dapper;
using Store.API.DTOs;
using Store.API.Instrumentation;
using Store.Infrastructure.Data;
using Store.Infrastructure.Messaging;
using Store.Infrastructure.Resilience;

public static class DiagnosticsEndpoints
{
    private static readonly ConcurrentDictionary<Guid, int> KnownInitialStocks = new(
        new Dictionary<Guid, int>
        {
            [Guid.Parse("11111111-1111-1111-1111-111111111111")] = 10,
            [Guid.Parse("22222222-2222-2222-2222-222222222222")] = 5,
            [Guid.Parse("33333333-3333-3333-3333-333333333333")] = 2
        });

    public static void MapDiagnosticsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/diagnostics")
                       .WithTags("Diagnostics & Load Testing (Fatias 2, 3, 4 e 6)");

        // RNF14: Endpoint de métricas no formato padrão Prometheus / OpenMetrics
        app.MapGet("/metrics", (
            StoreMetricsTracker metrics,
            PaymentGatewayCircuitBreaker circuitBreaker,
            StockReservationProcessor reservationProcessor,
            ReservationExpirationWorker expirationWorker) =>
        {
            var snap = metrics.GetSnapshot();
            var promText = string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"""
                # HELP store_catalog_requests_total Total de consultas ao catalogo (RF01)
                # TYPE store_catalog_requests_total counter
                store_catalog_requests_total {snap.CatalogRequests}
                # HELP store_checkout_attempts_total Total de solicitacoes de checkout recebidas (RF02)
                # TYPE store_checkout_attempts_total counter
                store_checkout_attempts_total {snap.CheckoutAttempts}
                # HELP store_checkout_confirmed_total Total de pedidos confirmados (RN01)
                # TYPE store_checkout_confirmed_total counter
                store_checkout_confirmed_total {snap.CheckoutConfirmed}
                # HELP store_checkout_out_of_stock_total Total de pedidos rejeitados por esgotamento
                # TYPE store_checkout_out_of_stock_total counter
                store_checkout_out_of_stock_total {snap.CheckoutOutOfStock}
                # HELP store_server_errors_total Total de erros HTTP 5xx (RNF08)
                # TYPE store_server_errors_total counter
                store_server_errors_total {snap.ServerErrors}
                # HELP store_checkout_avg_duration_ms Duracao media do checkout em milissegundos (RNF01)
                # TYPE store_checkout_avg_duration_ms gauge
                store_checkout_avg_duration_ms {snap.AvgCheckoutDurationMs:F2}
                # HELP store_circuit_breaker_suppressed_calls_total Chamadas suprimidas durante abertura do disjuntor (RNF10)
                # TYPE store_circuit_breaker_suppressed_calls_total counter
                store_circuit_breaker_suppressed_calls_total {circuitBreaker.SuppressedCallsCount}
                # HELP store_duplicate_events_discarded_total Eventos duplicados descartados por idempotencia (RNF06)
                # TYPE store_duplicate_events_discarded_total counter
                store_duplicate_events_discarded_total {reservationProcessor.DuplicateMessagesDiscardedCount}
                # HELP store_expired_reservations_compensated_total Reservas expiradas e compensadas (RF04)
                # TYPE store_expired_reservations_compensated_total counter
                store_expired_reservations_compensated_total {expirationWorker.ExpiredAndCompensatedCount}
                # HELP store_dead_letter_messages_total Mensagens encaminhadas para a DLQ (RNF11)
                # TYPE store_dead_letter_messages_total counter
                store_dead_letter_messages_total {reservationProcessor.DeadLetteredMessagesCount}
                """);
            return Results.Text(promText + "\n", "text/plain; version=0.0.4; charset=utf-8");
        })
        .WithName("GetPrometheusMetrics")
        .WithSummary("Expõe métricas de taxa de requisição, taxa de erro, duração e resiliência em formato Prometheus (RNF14)");

        group.MapGet("/metrics", (
            StoreMetricsTracker metrics,
            PaymentGatewayCircuitBreaker circuitBreaker,
            StockReservationProcessor reservationProcessor,
            ReservationExpirationWorker expirationWorker) =>
        {
            var snap = metrics.GetSnapshot();
            return Results.Ok(new StoreMetricsSummaryResponse(
                CatalogRequests: snap.CatalogRequests,
                CheckoutAttempts: snap.CheckoutAttempts,
                CheckoutConfirmed: snap.CheckoutConfirmed,
                CheckoutOutOfStock: snap.CheckoutOutOfStock,
                CheckoutPaymentRejected: snap.CheckoutPaymentRejected,
                ServerErrors: snap.ServerErrors,
                ServerErrorRatePercent: snap.ServerErrorRatePercent,
                AvgCatalogDurationMs: snap.AvgCatalogDurationMs,
                AvgCheckoutDurationMs: snap.AvgCheckoutDurationMs,
                Timestamp: DateTimeOffset.UtcNow,
                CircuitBreakerState: circuitBreaker.CurrentState.ToString(),
                CircuitBreakerSuppressedCalls: circuitBreaker.SuppressedCallsCount,
                DuplicateEventsDiscarded: reservationProcessor.DuplicateMessagesDiscardedCount,
                ExpiredReservationsCompensated: expirationWorker.ExpiredAndCompensatedCount,
                DeadLetterMessagesCount: reservationProcessor.DeadLetteredMessagesCount
            ));
        })
        .WithName("GetDiagnosticsMetrics")
        .WithSummary("Retorna as métricas acumuladas de vazão, latência, disjuntor, idempotência e expiração (Fatias 2, 3 e 4)");

        group.MapPost("/metrics/reset", (
            StoreMetricsTracker metrics,
            PaymentGatewayCircuitBreaker circuitBreaker) =>
        {
            metrics.Reset();
            circuitBreaker.Reset();
            return Results.Ok(new { message = "Métricas e Disjuntor reiniciados com sucesso." });
        })
        .WithName("ResetDiagnosticsMetrics")
        .WithSummary("Reinicia os contadores em memória e o estado do Disjuntor antes de uma bateria de teste");

        group.MapGet("/invariant/{productId:guid}", async (
            Guid productId,
            int? initialStock,
            IDbConnectionFactory connectionFactory,
            StockReservationProcessor reservationProcessor,
            PaymentGatewayCircuitBreaker circuitBreaker,
            CancellationToken ct) =>
        {
            await using var conn = await connectionFactory.CreateOpenConnectionAsync(ct);

            var productRow = await conn.QuerySingleOrDefaultAsync<(Guid Id, string Name, int StockQuantity)>(
                new CommandDefinition(
                    "SELECT id, name, stock_quantity FROM products WHERE id = @Id;",
                    new { Id = productId },
                    cancellationToken: ct));

            if (productRow.Id == Guid.Empty)
            {
                return Results.NotFound(new { error = $"Produto {productId} não encontrado para auditoria de invariante." });
            }

            var statusCounts = (await conn.QueryAsync<(string Status, int Total)>(
                new CommandDefinition(
                    "SELECT status, COUNT(*)::int AS total FROM orders WHERE product_id = @Id GROUP BY status;",
                    new { Id = productId },
                    cancellationToken: ct)))
                .ToDictionary(r => r.Status, r => r.Total, StringComparer.OrdinalIgnoreCase);

            var unprocessedOutbox = await conn.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    "SELECT COUNT(*)::int FROM outbox_messages WHERE routing_key = @RoutingKey AND processed_at IS NULL;",
                    new { RoutingKey = productId.ToString() },
                    cancellationToken: ct));

            var dlqCount = await conn.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    "SELECT COUNT(*)::int FROM dead_letter_messages WHERE routing_key = @RoutingKey;",
                    new { RoutingKey = productId.ToString() },
                    cancellationToken: ct));

            int confirmed = statusCounts.GetValueOrDefault("Confirmed", 0);
            int activeReserved = statusCounts.GetValueOrDefault("StockReserved", 0)
                               + statusCounts.GetValueOrDefault("PaymentApproved", 0);
            int released = statusCounts.GetValueOrDefault("ReservationReleased", 0);
            int rejectedOos = statusCounts.GetValueOrDefault("RejectedOutOfStock", 0);
            int createdPending = statusCounts.GetValueOrDefault("Created", 0);
            int paymentFailed = statusCounts.GetValueOrDefault("PaymentFailed", 0);

            int referenceInitialStock = initialStock
                ?? (KnownInitialStocks.TryGetValue(productId, out var known)
                    ? known
                    : productRow.StockQuantity + confirmed + activeReserved);

            bool stockNeverNegative = productRow.StockQuantity >= 0;
            int consumedUnits = confirmed + activeReserved;
            int oversoldUnits = Math.Max(0, consumedUnits - referenceInitialStock);
            bool invariantValid = stockNeverNegative
                               && ((referenceInitialStock - productRow.StockQuantity) == consumedUnits)
                               && (oversoldUnits == 0);

            return Results.Ok(new StockInvariantAuditResponse(
                ProductId: productRow.Id,
                ProductName: productRow.Name,
                InitialStockReference: referenceInitialStock,
                CurrentStock: productRow.StockQuantity,
                ConfirmedOrders: confirmed,
                ActiveStockReservedOrders: activeReserved,
                ReservationReleasedOrders: released,
                RejectedOutOfStockOrders: rejectedOos,
                CreatedPendingOrders: createdPending,
                PaymentFailedOrders: paymentFailed,
                UnprocessedOutboxMessages: unprocessedOutbox,
                InFlightPayments: reservationProcessor.InFlightPaymentsCount,
                OversoldUnits: oversoldUnits,
                StockNeverNegative: stockNeverNegative,
                InvariantRN01Valid: invariantValid,
                AuditedAt: DateTimeOffset.UtcNow,
                CircuitBreakerState: circuitBreaker.CurrentState.ToString(),
                CircuitBreakerSuppressedCalls: circuitBreaker.SuppressedCallsCount,
                DuplicateMessagesDiscarded: reservationProcessor.DuplicateMessagesDiscardedCount,
                DeadLetterMessagesCount: dlqCount
            ));
        })
        .WithName("AuditStockInvariant")
        .WithSummary("Verifica automaticamente a invariante de estoque RN01 e o estado da fila/outbox no banco de dados (Seção 11.2)");

        // Endpoint de controle de câmera lenta didática para visualização em sala de aula
        group.MapPost("/pacing", (
            DidacticPacingRequest req,
            OutboxPublisherWorker outboxWorker,
            StockReservationProcessor reservationProcessor) =>
        {
            outboxWorker.DidacticDelayMs = req.SlowMoDelayMs;
            reservationProcessor.DidacticDelayMs = req.SlowMoDelayMs;
            return Results.Ok(new
            {
                slowMoDelayMs = req.SlowMoDelayMs,
                mode = req.SlowMoDelayMs > 0 ? "DidacticSlowMotion" : "RealTimeFullSpeed"
            });
        })
        .WithName("SetDidacticPacing")
        .WithSummary("Configura pausa didática opcional (câmera lenta) no Outbox e na Reserva para demonstração visual em aula");

        // Endpoint de telemetria em tempo real para o Painel Visualizador da Arquitetura (Porta 3005 /monitor)
        group.MapGet("/live-flow", async (
            IDbConnectionFactory connectionFactory,
            StoreMetricsTracker metrics,
            PaymentGatewayCircuitBreaker circuitBreaker,
            PartitionedEventBus eventBus,
            OutboxPublisherWorker outboxWorker,
            StockReservationProcessor reservationProcessor,
            ReservationExpirationWorker expirationWorker,
            CancellationToken ct) =>
        {
            await using var conn = await connectionFactory.CreateOpenConnectionAsync(ct);

            var products = (await conn.QueryAsync<(Guid Id, string Name, decimal Price, int StockQuantity)>(
                new CommandDefinition(
                    "SELECT id, name, price, stock_quantity FROM products ORDER BY name ASC;",
                    cancellationToken: ct))).AsList();

            var statusByProduct = (await conn.QueryAsync<(Guid ProductId, string Status, int Total)>(
                new CommandDefinition(
                    "SELECT product_id, status, COUNT(*)::int AS total FROM orders GROUP BY product_id, status;",
                    cancellationToken: ct))).AsList();

            var outboxStats = await conn.QuerySingleAsync<(int Unprocessed, int Processed)>(
                new CommandDefinition("""
                    SELECT
                        COUNT(*) FILTER (WHERE processed_at IS NULL)::int AS unprocessed,
                        COUNT(*) FILTER (WHERE processed_at IS NOT NULL)::int AS processed
                    FROM outbox_messages;
                """, cancellationToken: ct));

            var recentOrders = (await conn.QueryAsync<LiveOrderFlowItem>(
                new CommandDefinition("""
                    SELECT
                        o.id AS OrderId,
                        o.product_id AS ProductId,
                        p.name AS ProductName,
                        o.customer_name AS CustomerName,
                        o.customer_email AS CustomerEmail,
                        o.payment_method AS PaymentMethod,
                        o.payment_token AS PaymentToken,
                        o.gateway_charge_id AS GatewayChargeId,
                        o.status AS Status,
                        o.version AS Version,
                        o.failure_reason AS FailureReason,
                        o.total_amount AS TotalAmount,
                        o.created_at AS CreatedAt,
                        o.updated_at AS UpdatedAt
                    FROM orders o
                    JOIN products p ON p.id = o.product_id
                    ORDER BY o.created_at DESC
                    LIMIT 40;
                """, cancellationToken: ct))).AsList();

            foreach (var ord in recentOrders)
            {
                ord.Partition = eventBus.ComputePartition(ord.ProductId);
            }

            var productFlows = products.Select(p =>
            {
                var pCounts = statusByProduct
                    .Where(s => s.ProductId == p.Id)
                    .ToDictionary(s => s.Status, s => s.Total, StringComparer.OrdinalIgnoreCase);

                int created = pCounts.GetValueOrDefault("Created", 0);
                int reserved = pCounts.GetValueOrDefault("StockReserved", 0) + pCounts.GetValueOrDefault("PaymentApproved", 0);
                int confirmed = pCounts.GetValueOrDefault("Confirmed", 0);
                int released = pCounts.GetValueOrDefault("ReservationReleased", 0);
                int rejectedOos = pCounts.GetValueOrDefault("RejectedOutOfStock", 0);

                int initialRef = KnownInitialStocks.TryGetValue(p.Id, out var k)
                    ? k
                    : p.StockQuantity + confirmed + reserved;

                bool invValid = p.StockQuantity >= 0 && (initialRef - p.StockQuantity) == (confirmed + reserved);

                return new
                {
                    productId = p.Id,
                    name = p.Name,
                    price = p.Price,
                    partition = eventBus.ComputePartition(p.Id),
                    initialStock = initialRef,
                    currentStock = p.StockQuantity,
                    createdInQueue = created,
                    activeReserved = reserved,
                    confirmedOrders = confirmed,
                    releasedByCompensation = released,
                    rejectedOutOfStock = rejectedOos,
                    invariantRN01Valid = invValid
                };
            }).ToList();

            var partitions = Enumerable.Range(0, eventBus.PartitionCount).Select(pIdx => new
            {
                partitionIndex = pIdx,
                queueName = $"store.orders.reservation.p{pIdx}",
                queuedCreated = recentOrders.Count(o => o.Partition == pIdx && o.Status == "Created"),
                activeReserved = recentOrders.Count(o => o.Partition == pIdx && (o.Status == "StockReserved" || o.Status == "PaymentApproved")),
                confirmed = recentOrders.Count(o => o.Partition == pIdx && o.Status == "Confirmed"),
                rejectedOrReleased = recentOrders.Count(o => o.Partition == pIdx && (o.Status == "RejectedOutOfStock" || o.Status == "ReservationReleased"))
            }).ToList();

            var snap = metrics.GetSnapshot();

            return Results.Ok(new
            {
                timestamp = DateTimeOffset.UtcNow,
                slowMoDelayMs = outboxWorker.DidacticDelayMs,
                pipeline = new
                {
                    httpCheckoutAttempts = snap.CheckoutAttempts,
                    outboxPending = outboxStats.Unprocessed,
                    outboxPublished = outboxStats.Processed,
                    inFlightGatewayPayments = reservationProcessor.InFlightPaymentsCount,
                    circuitBreakerState = circuitBreaker.CurrentState.ToString(),
                    circuitBreakerSuppressedCalls = circuitBreaker.SuppressedCallsCount,
                    duplicateEventsDiscarded = reservationProcessor.DuplicateMessagesDiscardedCount,
                    expiredReservationsCompensated = expirationWorker.ExpiredAndCompensatedCount,
                    deadLetterMessages = reservationProcessor.DeadLetteredMessagesCount
                },
                products = productFlows,
                partitions,
                recentOrders
            });
        })
        .WithName("GetLiveArchitectureFlow")
        .WithSummary("Retorna o estado completo em tempo real do fluxo arquitetural para o visualizador da porta 3005");

        group.MapPost("/reset-product", async (
            ResetProductStockRequest request,
            IDbConnectionFactory connectionFactory,
            StoreMetricsTracker metrics,
            CancellationToken ct) =>
        {
            if (request.ProductId == Guid.Empty || request.InitialStock < 0)
            {
                return Results.BadRequest(new { error = "ProductId válido e InitialStock >= 0 são obrigatórios." });
            }

            await using var conn = await connectionFactory.CreateOpenConnectionAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);

            await conn.ExecuteAsync(
                new CommandDefinition("""
                    DELETE FROM outbox_messages WHERE routing_key = @RoutingKey;
                    DELETE FROM processed_messages WHERE aggregate_id IN (SELECT id FROM orders WHERE product_id = @ProductId);
                    DELETE FROM idempotency_keys WHERE order_id IN (SELECT id FROM orders WHERE product_id = @ProductId);
                    DELETE FROM orders WHERE product_id = @ProductId;
                """,
                new { request.ProductId, RoutingKey = request.ProductId.ToString() },
                tx,
                cancellationToken: ct));

            var updated = await conn.ExecuteAsync(
                new CommandDefinition(
                    "UPDATE products SET stock_quantity = @InitialStock, updated_at = NOW() WHERE id = @ProductId;",
                    new { request.ProductId, request.InitialStock },
                    tx,
                    cancellationToken: ct));

            if (updated == 0)
            {
                var name = string.IsNullOrWhiteSpace(request.Name) ? "Microlote Benchmark k6" : request.Name;
                var price = request.Price ?? 58.00m;
                var defaultSvg = "data:image/svg+xml;utf8,%3Csvg%20xmlns%3D%22http%3A%2F%2Fwww.w3.org%2F2000%2Fsvg%22%20viewBox%3D%220%200%20800%201000%22%3E%3Crect%20width%3D%22800%22%20height%3D%221000%22%20fill%3D%22%2317362c%22%2F%3E%3Crect%20x%3D%22190%22%20y%3D%22170%22%20width%3D%22420%22%20height%3D%22620%22%20rx%3D%2218%22%20fill%3D%22%23f5f0e5%22%20stroke%3D%22%23d9a45b%22%20stroke-width%3D%223%22%2F%3E%3Ctext%20x%3D%22400%22%20y%3D%22472%22%20text-anchor%3D%22middle%22%20font-family%3D%22Georgia%2C%20serif%22%20font-size%3D%2238%22%20font-weight%3D%22bold%22%20fill%3D%22%2317362c%22%3EMicrolote%20Especial%3C%2Ftext%3E%3C%2Fsvg%3E";
                await conn.ExecuteAsync(
                    new CommandDefinition("""
                        INSERT INTO products (id, name, description, origin, notes, price, image_url, stock_quantity, created_at, updated_at)
                        VALUES (@ProductId, @Name, 'Lote dedicado para validação automatizada de carga e invariante RN01', 'Caparaó · 250g', 'Flor de laranjeira, mel e cacau', @Price, @ImageUrl, @InitialStock, NOW(), NOW());
                    """,
                    new { request.ProductId, Name = name, Price = price, ImageUrl = defaultSvg, request.InitialStock },
                    tx,
                    cancellationToken: ct));
            }

            await tx.CommitAsync(ct);

            KnownInitialStocks[request.ProductId] = request.InitialStock;
            CheckoutEndpoints.InvalidateProductCache(request.ProductId);
            metrics.Reset();

            return Results.Ok(new
            {
                productId = request.ProductId,
                initialStock = request.InitialStock,
                ordersCleared = true,
                outboxCleared = true,
                metricsReset = true,
                preparedAt = DateTimeOffset.UtcNow
            });
        })
        .WithName("ResetProductForLoadTest")
        .WithSummary("Prepara deterministicamente o estoque de um produto e limpa pedidos, outbox e chaves de idempotência para o setup() do k6");
    }
}
