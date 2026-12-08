using Dapper;
using Store.API.Endpoints;
using Store.API.Instrumentation;
using Store.API.Security;
using Store.API.Visualizer;
using Store.Domain.Clients;
using Store.Domain.Messaging;
using Store.Domain.Repositories;
using Store.Infrastructure.Clients;
using Store.Infrastructure.Coordination;
using Store.Infrastructure.Data;
using Store.Infrastructure.Messaging;
using Store.Infrastructure.Reconciliation;
using Store.Infrastructure.Repositories;
using Store.Infrastructure.Resilience;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddSingleton<StoreMetricsTracker>();
builder.Services.AddSingleton<PaymentGatewayCircuitBreaker>();
builder.Services.AddSingleton<CheckoutRateLimiter>();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("PostgreSQL connection string 'Postgres' is not configured.");

builder.Services.AddSingleton<IDbConnectionFactory>(new NpgsqlConnectionFactory(connectionString));
builder.Services.AddSingleton<PostgresDistributedCoordinator>();
builder.Services.AddSingleton<IProductRepository, ProductRepository>();
builder.Services.AddSingleton<IOrderRepository, OrderRepository>();
builder.Services.AddSingleton<IReconciliationRepository, ReconciliationRepository>();
builder.Services.AddSingleton<ReconciliationEtlService>();

var gatewayBaseUrl = builder.Configuration["PaymentGateway:BaseUrl"] ?? "http://localhost:5002";
builder.Services.AddHttpClient<IPaymentGatewayClient, HttpPaymentGatewayClient>(client =>
{
    client.BaseAddress = new Uri(gatewayBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(5);
});

// Fatias 3 e 4 (Marcos 2 e 3): Processador de reserva particionada, EventBus, OutboxPublisherWorker e ReservationExpirationWorker
builder.Services.AddSingleton<StockReservationProcessor>();
builder.Services.AddSingleton<PartitionedEventBus>();
builder.Services.AddSingleton<IPartitionedEventBus>(sp => sp.GetRequiredService<PartitionedEventBus>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<PartitionedEventBus>());

builder.Services.AddSingleton<OutboxPublisherWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<OutboxPublisherWorker>());

builder.Services.AddSingleton<ReservationExpirationWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ReservationExpirationWorker>());

var app = builder.Build();

// Garantir que o schema completo (Fatias 1 a 6) exista mesmo se o volume postgres_data for de uma execução anterior
using (var scope = app.Services.CreateScope())
{
    var dbFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
    try
    {
        await using var conn = await dbFactory.CreateOpenConnectionAsync();
        await conn.ExecuteAsync("""
            ALTER TABLE orders ADD COLUMN IF NOT EXISTS payment_method VARCHAR(30) NOT NULL DEFAULT 'Card';
            ALTER TABLE orders ADD COLUMN IF NOT EXISTS payment_token VARCHAR(120) NOT NULL DEFAULT 'tok_card_visa';
            ALTER TABLE orders ADD COLUMN IF NOT EXISTS gateway_charge_id VARCHAR(100);
            ALTER TABLE orders ADD COLUMN IF NOT EXISTS version INT NOT NULL DEFAULT 1;
            ALTER TABLE orders ADD COLUMN IF NOT EXISTS reserved_at TIMESTAMPTZ;
            ALTER TABLE orders ADD COLUMN IF NOT EXISTS reservation_expires_at TIMESTAMPTZ;

            CREATE INDEX IF NOT EXISTS idx_orders_expired_reservations
                ON orders (reservation_expires_at ASC)
                WHERE status = 'StockReserved';

            CREATE TABLE IF NOT EXISTS outbox_messages (
                id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                aggregate_id UUID NOT NULL,
                aggregate_version INT NOT NULL DEFAULT 1,
                event_type VARCHAR(120) NOT NULL,
                routing_key VARCHAR(120) NOT NULL,
                payload JSONB NOT NULL,
                correlation_id VARCHAR(120),
                created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                processed_at TIMESTAMPTZ,
                error TEXT
            );

            CREATE INDEX IF NOT EXISTS idx_outbox_unprocessed
                ON outbox_messages (created_at ASC)
                WHERE processed_at IS NULL;

            CREATE TABLE IF NOT EXISTS idempotency_keys (
                key VARCHAR(120) PRIMARY KEY,
                request_hash VARCHAR(128) NOT NULL,
                order_id UUID NOT NULL REFERENCES orders(id) ON DELETE CASCADE,
                status_code INT NOT NULL,
                response_payload JSONB NOT NULL,
                created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );

            CREATE TABLE IF NOT EXISTS processed_messages (
                message_id UUID NOT NULL,
                consumer_name VARCHAR(100) NOT NULL,
                aggregate_id UUID NOT NULL,
                aggregate_version INT NOT NULL,
                processed_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                PRIMARY KEY (message_id, consumer_name)
            );

            CREATE TABLE IF NOT EXISTS dead_letter_messages (
                id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                message_id UUID NOT NULL,
                event_type VARCHAR(120) NOT NULL,
                routing_key VARCHAR(120) NOT NULL,
                aggregate_id UUID NOT NULL,
                payload JSONB NOT NULL,
                failure_reason TEXT NOT NULL,
                exception_type VARCHAR(150) NOT NULL,
                retry_count INT NOT NULL DEFAULT 0,
                created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );

            CREATE TABLE IF NOT EXISTS reconciliation_reports (
                id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                settlement_date TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                file_name VARCHAR(200) NOT NULL,
                file_hash VARCHAR(128) NOT NULL UNIQUE,
                total_file_records INT NOT NULL DEFAULT 0,
                total_store_orders INT NOT NULL DEFAULT 0,
                matched_count INT NOT NULL DEFAULT 0,
                missing_in_store_count INT NOT NULL DEFAULT 0,
                missing_in_file_count INT NOT NULL DEFAULT 0,
                amount_mismatch_count INT NOT NULL DEFAULT 0,
                status_mismatch_count INT NOT NULL DEFAULT 0,
                pending_discrepancies_count INT NOT NULL DEFAULT 0,
                created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );

            CREATE TABLE IF NOT EXISTS reconciliation_items (
                id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                report_id UUID NOT NULL REFERENCES reconciliation_reports(id) ON DELETE CASCADE,
                order_id UUID,
                transaction_id VARCHAR(100),
                category VARCHAR(50) NOT NULL,
                store_status VARCHAR(50),
                gateway_status VARCHAR(50),
                store_amount NUMERIC(10, 2),
                gateway_amount NUMERIC(10, 2),
                is_discrepancy BOOLEAN NOT NULL DEFAULT FALSE,
                treatment_status VARCHAR(50) NOT NULL DEFAULT 'Resolved',
                description TEXT NOT NULL,
                created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );
        """);
    }
    catch
    {
        // Em testes onde o container sobe depois do Build(), o StoreApiFactory inicializa o schema
    }
}

app.UseCors();
app.UseMiddleware<CorrelationIdMiddleware>();

// Quando acessado pela porta dedicada 3005 na raiz ("/"), exibe diretamente o Visualizador Ao Vivo da Arquitetura
app.Use(async (context, next) =>
{
    if (context.Request.Path == "/" && context.Request.Host.Port == 3005)
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(LiveMonitorEndpoints.HtmlContent);
        return;
    }
    await next();
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", async (IDbConnectionFactory connectionFactory, PaymentGatewayCircuitBreaker circuitBreaker) =>
{
    try
    {
        await using var connection = await connectionFactory.CreateOpenConnectionAsync();
        var productCount = await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products;");
        var pendingOutbox = await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM outbox_messages WHERE processed_at IS NULL;");
        return Results.Ok(new
        {
            status = "Healthy",
            database = "Connected",
            productsInCatalog = productCount,
            pendingOutboxMessages = pendingOutbox,
            circuitBreakerState = circuitBreaker.CurrentState.ToString(),
            timestamp = DateTime.UtcNow
        });
    }
    catch (Exception ex)
    {
        return Results.Json(new
        {
            status = "Degraded",
            database = "Disconnected",
            error = ex.Message,
            timestamp = DateTime.UtcNow
        }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

// Registrar endpoints da API
app.MapCatalogEndpoints();
app.MapCheckoutEndpoints();
app.MapOrderEndpoints();
app.MapWebhookEndpoints();
app.MapReconciliationEndpoints();
app.MapDiagnosticsEndpoints();
app.MapLiveMonitorEndpoints();

app.Run();

public partial class Program { }
