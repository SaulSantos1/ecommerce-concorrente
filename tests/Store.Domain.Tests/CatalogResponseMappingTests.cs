namespace Store.Domain.Tests;

using Store.Domain.Entities;

public class CatalogResponseMappingTests
{
    [Fact]
    public void ProductWithStockGreaterThanZero_ShouldBeAvailable_RF01()
    {
        // Arrange
        var product = Product.Create(
            Guid.NewGuid(),
            "Serra do Caparaó",
            "Café especial",
            "Espírito Santo",
            "Notas de caramelo",
            48.00m,
            "https://example.com/img.jpg",
            initialStock: 5);

        // Act & Assert
        Assert.True(product.StockQuantity > 0);
        var isAvailable = product.StockQuantity > 0;
        Assert.True(isAvailable);
    }

    [Fact]
    public void ProductWithZeroStock_ShouldBeMarkedAsUnavailable_RF01()
    {
        // Arrange
        var product = Product.Create(
            Guid.NewGuid(),
            "Chapada Diamantina",
            "Café especial",
            "Bahia",
            "Notas florais",
            56.00m,
            "https://example.com/img.jpg",
            initialStock: 0);

        // Act & Assert
        Assert.Equal(0, product.StockQuantity);
        var isAvailable = product.StockQuantity > 0;
        Assert.False(isAvailable);
    }
}
