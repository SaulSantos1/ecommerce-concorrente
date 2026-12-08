using System.Net;
using System.Net.Http.Json;
using Store.API.DTOs;
using Store.IntegrationTests.Fixtures;

namespace Store.IntegrationTests;

[Collection("StoreApiCollection")]
public class CatalogApiTests
{
    private readonly HttpClient _client;
    private readonly StoreApiFactory _factory;

    public CatalogApiTests(StoreApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task GetCatalog_ReturnsOk_With3SeededProductsAndStockQuantities()
    {
        // Act - Consultar catálogo (RF01)
        var response = await _client.GetAsync("/api/catalog");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var products = await response.Content.ReadFromJsonAsync<List<ProductResponse>>();
        Assert.NotNull(products);
        Assert.True(products.Count >= 3);

        // Validar produto 1: Serra do Caparaó
        var caparao = products.FirstOrDefault(p => p.Name == "Serra do Caparaó");
        Assert.NotNull(caparao);
        Assert.Equal(48.00m, caparao.Price);
        Assert.True(caparao.StockQuantity >= 0);
        Assert.True(caparao.IsAvailable);

        // Validar produto 2: Mantiqueira
        var mantiqueira = products.FirstOrDefault(p => p.Name == "Mantiqueira");
        Assert.NotNull(mantiqueira);
        Assert.Equal(52.00m, mantiqueira.Price);
        Assert.True(mantiqueira.StockQuantity >= 0);
        Assert.True(mantiqueira.IsAvailable);

        // Validar produto 3: Chapada Diamantina
        var chapada = products.FirstOrDefault(p => p.Name == "Chapada Diamantina");
        Assert.NotNull(chapada);
        Assert.Equal(56.00m, chapada.Price);
        Assert.True(chapada.StockQuantity >= 0);
        Assert.True(chapada.IsAvailable);
    }

    [Fact]
    public async Task HealthEndpoint_ReturnsHealthy_WithRealPostgresConnection()
    {
        // Act
        var response = await _client.GetAsync("/health");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("Healthy", content);
        Assert.Contains("Connected", content);
    }
}
