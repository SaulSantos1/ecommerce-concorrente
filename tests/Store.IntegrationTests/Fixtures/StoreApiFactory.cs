using System.Data;
using System.Data.Common;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Store.Domain.Clients;
using Store.Infrastructure.Clients;
using Store.Infrastructure.Data;
using Testcontainers.PostgreSql;

namespace Store.IntegrationTests.Fixtures;

public class StoreApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgresContainer = new PostgreSqlBuilder("postgres:16")
        .WithDatabase("store_test_db")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .WithCleanUp(true)
        .Build();

    public SimulatedPaymentGatewayHandler GatewayHandler { get; } = new();

    public string ConnectionString => _postgresContainer.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _postgresContainer.StartAsync();
        await InitializeDatabaseSchemaAndSeedAsync();
    }

    public new async Task DisposeAsync()
    {
        await _postgresContainer.StopAsync();
        await _postgresContainer.DisposeAsync();
        await base.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            // Substituir IDbConnectionFactory pela instância conectada ao Testcontainer
            var dbDescriptor = services.SingleOrDefault(d => d.ServiceType == typeof(IDbConnectionFactory));
            if (dbDescriptor != null)
            {
                services.Remove(dbDescriptor);
            }
            services.AddSingleton<IDbConnectionFactory>(new NpgsqlConnectionFactory(ConnectionString));

            // Substituir client do gateway para usar SimulatedPaymentGatewayHandler
            var gatewayDescriptor = services.SingleOrDefault(d => d.ServiceType == typeof(IPaymentGatewayClient));
            if (gatewayDescriptor != null)
            {
                services.Remove(gatewayDescriptor);
            }

            services.AddHttpClient<IPaymentGatewayClient, HttpPaymentGatewayClient>(client =>
            {
                client.BaseAddress = new Uri("http://localhost:5002");
                client.Timeout = TimeSpan.FromSeconds(5);
            })
            .ConfigurePrimaryHttpMessageHandler(() => GatewayHandler);
        });
    }

    public async Task<DbConnection> CreateDbConnectionAsync()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    public async Task ResetDatabaseAsync()
    {
        await using var connection = await CreateDbConnectionAsync();
        await connection.ExecuteAsync(@"
            DELETE FROM orders;
            DELETE FROM products;
        ");
        await InitializeDatabaseSchemaAndSeedAsync();
    }

    private async Task InitializeDatabaseSchemaAndSeedAsync()
    {
        await using var connection = await CreateDbConnectionAsync();

        // Schema DDL
        const string ddl = @"
            CREATE TABLE IF NOT EXISTS products (
                id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                name VARCHAR(150) NOT NULL,
                description TEXT,
                origin VARCHAR(150) NOT NULL,
                notes TEXT NOT NULL,
                price NUMERIC(10, 2) NOT NULL CHECK (price >= 0),
                image_url TEXT,
                stock_quantity INT NOT NULL CHECK (stock_quantity >= 0),
                created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );

            CREATE TABLE IF NOT EXISTS orders (
                id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                product_id UUID NOT NULL REFERENCES products(id),
                quantity INT NOT NULL DEFAULT 1 CHECK (quantity = 1),
                total_amount NUMERIC(10, 2) NOT NULL CHECK (total_amount >= 0),
                customer_name VARCHAR(150) NOT NULL,
                customer_email VARCHAR(150) NOT NULL,
                payment_method VARCHAR(30) NOT NULL DEFAULT 'Card',
                payment_token VARCHAR(120) NOT NULL DEFAULT 'tok_card_visa',
                gateway_charge_id VARCHAR(100),
                status VARCHAR(50) NOT NULL,
                failure_reason TEXT,
                version INT NOT NULL DEFAULT 1 CHECK (version >= 1),
                reserved_at TIMESTAMPTZ,
                reservation_expires_at TIMESTAMPTZ,
                created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );

            CREATE INDEX IF NOT EXISTS idx_orders_expired_reservations
                ON orders (reservation_expires_at ASC)
                WHERE status = 'StockReserved';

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
        ";
        await connection.ExecuteAsync(ddl);

        // Seed com os 3 cafés da proposta
        const string seed = @"
            INSERT INTO products (id, name, description, origin, notes, price, image_url, stock_quantity)
            VALUES 
                (
                    '11111111-1111-1111-1111-111111111111',
                    'Serra do Caparaó',
                    'Lote exclusivo colhido nas encostas do Caparaó. Perfil sensorial equilibrado com notas florais e corpo aveludado.',
                    'Espírito Santo · 250g',
                    'Caramelo, cacau e frutas amarelas',
                    48.00,
                    'https://images.unsplash.com/photo-1696568720409-fd8d89eafa1d?auto=format&fit=crop&w=1000&q=85',
                    10
                ),
                (
                    '22222222-2222-2222-2222-222222222222',
                    'Mantiqueira',
                    'Produzido em alta altitude no sul de Minas. Doçura acentuada e retrogosto prolongado de cacau nobre.',
                    'Minas Gerais · 250g',
                    'Mel, castanha e chocolate ao leite',
                    52.00,
                    'https://images.unsplash.com/photo-1696568720340-511ebe9c838d?auto=format&fit=crop&w=1000&q=85',
                    5
                ),
                (
                    '33333333-3333-3333-3333-333333333333',
                    'Chapada Diamantina',
                    'Micro-lote de terroir vulcânico e altitude elevada. Acidez cítrica brilhante e aroma marcante.',
                    'Bahia · 250g',
                    'Rapadura, laranja e especiarias',
                    56.00,
                    'https://images.unsplash.com/photo-1585849603483-3801c6ff7a1d?auto=format&fit=crop&w=1000&q=85',
                    2
                )
            ON CONFLICT (id) DO UPDATE SET 
                stock_quantity = EXCLUDED.stock_quantity;
        ";
        await connection.ExecuteAsync(seed);
    }
}
