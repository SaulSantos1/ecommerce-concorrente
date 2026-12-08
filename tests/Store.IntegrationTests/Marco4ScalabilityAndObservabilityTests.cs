using System.Net;
using System.Net.Http.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Store.API.DTOs;
using Store.Domain.Entities;
using Store.Infrastructure.Coordination;
using Store.IntegrationTests.Fixtures;

namespace Store.IntegrationTests;

/// <summary>
/// Fatia 6 (Semanas 13 a 16 — Marco 4): Testes de integração validando:
/// - OE6 / RNF12: Escalabilidade horizontal e regimes de coordenação entre múltiplas instâncias
///   (FOR UPDATE SKIP LOCKED no Outbox + pg_try_advisory_lock para tarefas únicas);
/// - RNF13: Propagação do identificador de correlação (X-Correlation-Id) por todos os processos,
///   inclusive através da fila de mensagens até o Gateway de Pagamentos;
/// - RNF14: Exposição de métricas de taxa de requisição, taxa de erro e duração em formato Prometheus (/metrics);
/// - RNF17: Limitação de taxa (Rate Limiting) por usuário e por origem no endereço de checkout.
/// </summary>
[Collection("StoreApiCollection")]
public class Marco4ScalabilityAndObservabilityTests
{
    private readonly HttpClient _client;
    private readonly StoreApiFactory _factory;

    public Marco4ScalabilityAndObservabilityTests(StoreApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task OutboxWorkClaiming_WithForUpdateSkipLocked_DistributesDisjointBatchesAcrossMultipleInstances_OE6_RNF12()
    {
        // Arrange: Inserir 10 mensagens na tabela outbox_messages com event_type isolado do worker padrão
        var coordinator = _factory.Services.GetRequiredService<PostgresDistributedCoordinator>();
        var routingKey = $"skip-locked-test-{Guid.NewGuid():N}";
        var insertedIds = new List<Guid>();

        await using (var conn = await _factory.CreateDbConnectionAsync())
        await using (var tx = await conn.BeginTransactionAsync())
        {
            for (int i = 0; i < 10; i++)
            {
                var msg = OutboxMessage.Create(
                    aggregateId: Guid.NewGuid(),
                    aggregateVersion: 1,
                    eventType: "IsolatedSkipLockedTestEvent",
                    routingKey: routingKey,
                    payload: "{}",
                    correlationId: $"corr-{i}");
                insertedIds.Add(msg.Id);

                await conn.ExecuteAsync("""
                    INSERT INTO outbox_messages (id, aggregate_id, aggregate_version, event_type, routing_key, payload, correlation_id, created_at)
                    VALUES (@Id, @AggregateId, @AggregateVersion, @EventType, @RoutingKey, @Payload::jsonb, @CorrelationId, @CreatedAt);
                """, msg, tx);
            }
            await tx.CommitAsync();
        }

        // Act: 3 réplicas concorrentes reivindicando lotes de 4 mensagens via FOR UPDATE SKIP LOCKED
        var replicaTasks = Enumerable.Range(1, 3).Select(_ =>
            coordinator.ClaimAndMarkOutboxBatchAsync(batchSize: 4, routingKeyFilter: routingKey));

        var batches = await Task.WhenAll(replicaTasks);
        var allClaimedIds = batches.SelectMany(b => b.Select(m => m.Id)).Where(id => insertedIds.Contains(id)).ToList();

        // Assert: todas as 10 mensagens foram reivindicadas e NENHUMA mensagem foi entregue a duas réplicas!
        Assert.Equal(10, allClaimedIds.Count);
        Assert.Equal(10, allClaimedIds.Distinct().Count());
    }

    [Fact]
    public async Task AdvisoryLock_CoordinatesSingletonPeriodicTask_AcrossMultipleConnections_OE6_RNF12()
    {
        var coordinator = _factory.Services.GetRequiredService<PostgresDistributedCoordinator>();
        const long testLockKey = 99112233L;

        // Manter o advisory lock adquirido em uma conexão simulando a Réplica 1 (Líder)
        await using var leaderConn = await _factory.CreateDbConnectionAsync();
        var acquiredByLeader = await leaderConn.ExecuteScalarAsync<bool>(
            "SELECT pg_try_advisory_lock(@Key);", new { Key = testLockKey });
        Assert.True(acquiredByLeader);

        try
        {
            // Réplica 2 tenta executar a tarefa única enquanto a Réplica 1 detém o lock
            var (acquiredByReplica2, result2) = await coordinator.TryExecuteWithAdvisoryLockAsync(
                testLockKey,
                _ => Task.FromResult(42));

            Assert.False(acquiredByReplica2);
            Assert.Equal(0, result2);
        }
        finally
        {
            await leaderConn.ExecuteScalarAsync<bool>(
                "SELECT pg_advisory_unlock(@Key);", new { Key = testLockKey });
        }

        // Após liberação pela Réplica 1, a próxima execução adquire o lock com sucesso
        var (acquiredAfterRelease, resultAfter) = await coordinator.TryExecuteWithAdvisoryLockAsync(
            testLockKey,
            _ => Task.FromResult(42));

        Assert.True(acquiredAfterRelease);
        Assert.Equal(42, resultAfter);
    }

    [Fact]
    public async Task EndToEndCorrelationId_IsPropagatedFromHttpThroughOutboxAndQueueToPaymentGateway_RNF13()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 2,
            Name: "Microlote Rastreabilidade RNF13",
            Price: 54.00m
        ));

        var expectedCorrelationId = $"trace-marco4-{Guid.NewGuid():N}";

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/checkout/async")
        {
            Content = JsonContent.Create(new CheckoutRequest(
                ProductId: productId,
                CustomerName: "Saul Santos",
                CustomerEmail: "saulmarinho+trace@example.com.br",
                PaymentMethod: "Pix",
                PaymentToken: "tok_pix_instant"
            ))
        };
        req.Headers.Add("X-Correlation-Id", expectedCorrelationId);

        // Act
        var res = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
        var accepted = await res.Content.ReadFromJsonAsync<CheckoutAcceptedResponse>();
        Assert.NotNull(accepted);

        // Aguardar pedido convergir para Confirmed
        for (int i = 0; i < 40; i++)
        {
            var status = await _client.GetFromJsonAsync<OrderStatusResponse>($"/api/orders/{accepted.OrderId}");
            if (status is { IsTerminal: true }) break;
            await Task.Delay(50);
        }

        // Assert (RNF13): O exato X-Correlation-Id atravessou a Store.API -> outbox_messages -> fila particionada -> PaymentGateway!
        Assert.True(_factory.GatewayHandler.CorrelationIdsByOrder.TryGetValue(accepted.OrderId, out var gatewayReceivedCorrelationId));
        Assert.Equal(expectedCorrelationId, gatewayReceivedCorrelationId);
    }

    [Fact]
    public async Task PrometheusMetricsEndpoint_ExposesRequestRateErrorRateDurationAndResilienceMetrics_RNF14()
    {
        // Act
        await _client.GetAsync("/api/catalog");
        var metricsRes = await _client.GetAsync("/metrics");

        // Assert
        Assert.Equal(HttpStatusCode.OK, metricsRes.StatusCode);
        var body = await metricsRes.Content.ReadAsStringAsync();

        Assert.Contains("store_catalog_requests_total", body);
        Assert.Contains("store_checkout_attempts_total", body);
        Assert.Contains("store_server_errors_total", body);
        Assert.Contains("store_checkout_avg_duration_ms", body);
        Assert.Contains("store_circuit_breaker_suppressed_calls_total", body);
        Assert.Contains("store_duplicate_events_discarded_total", body);
        Assert.Contains("store_expired_reservations_compensated_total", body);
        Assert.Contains("store_dead_letter_messages_total", body);
    }

    [Fact]
    public async Task CheckoutRateLimiter_EnforcesPerUserAndPerOriginLimits_Returning429TooManyRequests_RNF17()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 10,
            Name: "Microlote Rate Limit RNF17",
            Price: 48.00m
        ));

        var userEmail = $"ratelimit-{Guid.NewGuid():N}@example.com.br";

        // Act: Enviar 3 requisições com limite customizado de 2 requisições por minuto para o usuário (X-RateLimit-User-Max: 2)
        HttpStatusCode[] statuses = new HttpStatusCode[3];
        for (int i = 0; i < 3; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/checkout/async")
            {
                Content = JsonContent.Create(new CheckoutRequest(productId, "Saul Santos", userEmail))
            };
            req.Headers.Add("X-RateLimit-User-Max", "2");

            var res = await _client.SendAsync(req);
            statuses[i] = res.StatusCode;
        }

        // Assert: As 2 primeiras são aceitas (202 Accepted) e a 3ª é bloqueada com 429 Too Many Requests (RNF17)!
        Assert.Equal(HttpStatusCode.Accepted, statuses[0]);
        Assert.Equal(HttpStatusCode.Accepted, statuses[1]);
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[2]);
    }

    [Fact]
    public async Task LiveArchitectureMonitor_And_LiveFlowTelemetry_ReturnRealTimePipelineState()
    {
        var monitorRes = await _client.GetAsync("/monitor");
        Assert.Equal(HttpStatusCode.OK, monitorRes.StatusCode);
        var html = await monitorRes.Content.ReadAsStringAsync();
        Assert.Contains("Visualizador em Tempo Real da Arquitetura", html);

        var flowRes = await _client.GetAsync("/api/diagnostics/live-flow");
        Assert.Equal(HttpStatusCode.OK, flowRes.StatusCode);
        var flowJson = await flowRes.Content.ReadAsStringAsync();
        Assert.Contains("partitions", flowJson);
        Assert.Contains("recentOrders", flowJson);
    }
}
