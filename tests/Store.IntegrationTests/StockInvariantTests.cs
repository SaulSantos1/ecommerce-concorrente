using System.Net;
using System.Net.Http.Json;
using Dapper;
using Store.API.DTOs;
using Store.IntegrationTests.Fixtures;

namespace Store.IntegrationTests;

[Collection("StoreApiCollection")]
public class StockInvariantTests
{
    private readonly HttpClient _client;
    private readonly StoreApiFactory _factory;

    public StockInvariantTests(StoreApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task StockInvariant_IsPreserved_AcrossMixOfSuccessfulFailedAndDepletedPurchases()
    {
        // 1. Arrange - Criar produto dedicado para o teste de invariante
        var productId = Guid.NewGuid();
        const int initialStock = 5;
        const decimal price = 60.00m;

        await using var connection = await _factory.CreateDbConnectionAsync();
        await connection.ExecuteAsync(@"
            INSERT INTO products (id, name, description, origin, notes, price, image_url, stock_quantity)
            VALUES (@Id, 'Micro-lote Invariante RN01', 'Lote de teste', 'Cerrado Mineiro', 'Notas florais', @Price, 'url', @Stock);
        ", new { Id = productId, Price = price, Stock = initialStock });

        // 2. Act - Executar bateria de operações
        // Cenário A: 3 compras com sucesso
        for (int i = 0; i < 3; i++)
        {
            var req = new CheckoutRequest(productId, $"Comprador {i + 1}", $"comprador{i + 1}@example.com.br");
            var res = await _client.PostAsJsonAsync("/api/checkout", req);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        // Cenário B: 2 compras com pagamento recusado (deve reservar e liberar/compensar)
        for (int i = 0; i < 2; i++)
        {
            var req = new CheckoutRequest(productId, $"Saul Recusar {i + 1}", $"saulmarinho{i + 1}@recusado.com.br");
            var res = await _client.PostAsJsonAsync("/api/checkout", req);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        }

        // Cenário C: Comprar as 2 unidades restantes com sucesso até esgotar
        for (int i = 0; i < 2; i++)
        {
            var req = new CheckoutRequest(productId, $"Comprador Final {i + 1}", $"comprador_final{i + 1}@example.com.br");
            var res = await _client.PostAsJsonAsync("/api/checkout", req);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        // Cenário D: Tentar comprar com estoque totalmente esgotado (deve retornar OUT_OF_STOCK)
        for (int i = 0; i < 2; i++)
        {
            var req = new CheckoutRequest(productId, $"Comprador Tardia {i + 1}", $"tardia{i + 1}@example.com.br");
            var res = await _client.PostAsJsonAsync("/api/checkout", req);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
            var body = await res.Content.ReadFromJsonAsync<CheckoutErrorResponse>();
            Assert.NotNull(body);
            Assert.Equal("OUT_OF_STOCK", body.Code);
        }

        // 3. Assert - Validação profunda da Invariante de Estoque (RN01) no PostgreSQL real
        var query = @"
            SELECT 
                p.id, 
                p.stock_quantity AS current_stock,
                COALESCE(SUM(CASE WHEN o.status = 'Confirmed' THEN o.quantity ELSE 0 END), 0) AS total_sold,
                COALESCE(SUM(CASE WHEN o.status = 'ReservationReleased' THEN o.quantity ELSE 0 END), 0) AS total_released,
                COALESCE(SUM(CASE WHEN o.status NOT IN ('Confirmed', 'ReservationReleased') THEN o.quantity ELSE 0 END), 0) AS total_pending
            FROM products p
            LEFT JOIN orders o ON o.product_id = p.id
            WHERE p.id = @Id
            GROUP BY p.id, p.stock_quantity;
        ";

        var invariantReport = await connection.QuerySingleAsync<dynamic>(query, new { Id = productId });

        int currentStock = (int)invariantReport.current_stock;
        int totalSold = Convert.ToInt32(invariantReport.total_sold);
        int totalReleased = Convert.ToInt32(invariantReport.total_released);
        int totalPending = Convert.ToInt32(invariantReport.total_pending);

        // Invariante 1: O estoque final nunca pode ser negativo
        Assert.True(currentStock >= 0, $"Estoque atual ({currentStock}) não pode ser negativo.");

        // Invariante 2: 5 unidades foram vendidas no total (3 no início + 2 no final)
        Assert.Equal(5, totalSold);

        // Invariante 3: 0 unidades restam no estoque
        Assert.Equal(0, currentStock);

        // Invariante 4: As reservas recusadas (2) foram devidamente liberadas
        Assert.Equal(2, totalReleased);

        // Invariante 5: Nenhuma reserva ficou em estado pendente ou órfão
        Assert.Equal(0, totalPending);

        // Invariante Fundamental RN01: Estoque Atual + Total Vendido == Estoque Inicial
        Assert.Equal(initialStock, currentStock + totalSold);
    }

    [Fact]
    public async Task UniversalStockInvariant_HoldsAcrossAllCatalogProducts()
    {
        // Verifica se a invariante RN01 (stock >= 0) é respeitada em todos os produtos do banco
        await using var connection = await _factory.CreateDbConnectionAsync();

        var products = await connection.QueryAsync<dynamic>(@"
            SELECT 
                p.id, 
                p.name, 
                p.stock_quantity,
                COALESCE(SUM(CASE WHEN o.status = 'Confirmed' THEN o.quantity ELSE 0 END), 0) AS confirmed_orders
            FROM products p
            LEFT JOIN orders o ON o.product_id = p.id
            GROUP BY p.id, p.name, p.stock_quantity;
        ");

        foreach (var p in products)
        {
            int stock = (int)p.stock_quantity;
            int confirmed = Convert.ToInt32(p.confirmed_orders);

            // Estoque nunca é menor que zero
            Assert.True(stock >= 0, $"Produto {p.name} tem estoque inconsistente ({stock}).");
            Assert.True(confirmed >= 0, $"Produto {p.name} tem contagem negativa de pedidos.");
        }
    }
}
