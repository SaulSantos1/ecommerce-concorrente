namespace Store.Domain.Tests;

using Store.Domain.Entities;
using Store.Domain.Exceptions;

public class StockInvariantTests
{
    private readonly Guid _sampleProductId = Guid.NewGuid();

    [Fact]
    public void ProductCreation_WithInitialStock_ShouldPreserveInvariant_RN01()
    {
        // Arrange & Act
        var product = Product.Create(
            _sampleProductId,
            "Serra do Caparaó",
            "Café especial",
            "Espírito Santo · 250g",
            "Notas de caramelo",
            48.00m,
            "https://example.com/caparao.jpg",
            initialStock: 10);

        // Assert
        Assert.Equal(10, product.InitialStock);
        Assert.Equal(10, product.StockQuantity);
        Assert.Equal(0, product.ReservedUnits);
        Assert.Equal(0, product.SoldUnits);
        Assert.True(product.IsInvariantPreserved());
    }

    [Fact]
    public void ReserveUnit_DecrementsStock_IncrementsReserved_PreservesInvariant_RN01()
    {
        // Arrange
        var product = Product.Create(
            _sampleProductId,
            "Serra do Caparaó",
            "Café especial",
            "Espírito Santo",
            "Notas de caramelo",
            48.00m,
            "https://example.com/img.jpg",
            initialStock: 3);

        // Act
        product.ReserveUnit();

        // Assert
        Assert.Equal(2, product.StockQuantity);
        Assert.Equal(1, product.ReservedUnits);
        Assert.Equal(0, product.SoldUnits);
        Assert.True(product.IsInvariantPreserved());
        // RN01: Reserved (1) + Sold (0) <= InitialStock (3)
        Assert.True(product.ReservedUnits + product.SoldUnits <= product.InitialStock);
    }

    [Fact]
    public void ReservingAllUnits_ReducesStockToZero_PreservesInvariant_RN01()
    {
        // Arrange
        var initialStock = 5;
        var product = Product.Create(
            _sampleProductId,
            "Mantiqueira",
            "Café especial",
            "Minas Gerais",
            "Mel e chocolate",
            52.00m,
            "https://example.com/img.jpg",
            initialStock: initialStock);

        // Act - Reserva todas as unidades
        for (int i = 0; i < initialStock; i++)
        {
            product.ReserveUnit();
            Assert.True(product.IsInvariantPreserved());
        }

        // Assert
        Assert.Equal(0, product.StockQuantity);
        Assert.Equal(initialStock, product.ReservedUnits);
        Assert.Equal(0, product.SoldUnits);
        Assert.True(product.IsInvariantPreserved());
    }

    [Fact]
    public void ReservingWhenStockIsZero_ShouldThrowOutOfStockException_PreservesInvariant_RN01()
    {
        // Arrange
        var product = Product.Create(
            _sampleProductId,
            "Chapada Diamantina",
            "Café especial",
            "Bahia",
            "Notas de frutas",
            56.00m,
            "https://example.com/img.jpg",
            initialStock: 1);

        product.ReserveUnit(); // Estoque vai para 0

        // Act & Assert - Tentativa além do estoque disponível
        var ex = Assert.Throws<OutOfStockException>(() => product.ReserveUnit());
        Assert.Equal(product.Id, ex.ProductId);

        // Invariante não pode ser violada
        Assert.Equal(0, product.StockQuantity);
        Assert.Equal(1, product.ReservedUnits);
        Assert.True(product.IsInvariantPreserved());
    }

    [Fact]
    public void ConfirmSale_DecrementsReserved_IncrementsSold_PreservesInvariant_RN01()
    {
        // Arrange
        var product = Product.Create(
            _sampleProductId,
            "Serra do Caparaó",
            "Café especial",
            "Espírito Santo",
            "Notas de cacau",
            48.00m,
            "https://example.com/img.jpg",
            initialStock: 4);

        product.ReserveUnit();
        product.ReserveUnit();

        // Act
        product.ConfirmSale();

        // Assert
        Assert.Equal(2, product.StockQuantity);
        Assert.Equal(1, product.ReservedUnits);
        Assert.Equal(1, product.SoldUnits);
        Assert.True(product.IsInvariantPreserved());
        Assert.True(product.ReservedUnits + product.SoldUnits <= product.InitialStock);
    }

    [Fact]
    public void ReleaseReservation_DecrementsReserved_IncrementsStock_PreservesInvariant_RN01()
    {
        // Arrange
        var product = Product.Create(
            _sampleProductId,
            "Serra do Caparaó",
            "Café especial",
            "Espírito Santo",
            "Notas de cacau",
            48.00m,
            "https://example.com/img.jpg",
            initialStock: 3);

        product.ReserveUnit(); // Stock: 2, Reserved: 1
        Assert.Equal(2, product.StockQuantity);

        // Act - Liberação após recusa de pagamento
        product.ReleaseReservation();

        // Assert
        Assert.Equal(3, product.StockQuantity);
        Assert.Equal(0, product.ReservedUnits);
        Assert.Equal(0, product.SoldUnits);
        Assert.True(product.IsInvariantPreserved());
    }

    [Fact]
    public void FullCycle_MixedOperations_MaintainsInvariantAtEveryStep_RN01()
    {
        // Arrange
        var initialStock = 10;
        var product = Product.Create(
            _sampleProductId,
            "Serra do Caparaó",
            "Café especial",
            "Espírito Santo",
            "Notas de cacau",
            48.00m,
            "https://example.com/img.jpg",
            initialStock: initialStock);

        // 1. Reservar 4 unidades
        for (int i = 0; i < 4; i++) product.ReserveUnit();
        Assert.True(product.IsInvariantPreserved());

        // 2. Confirmar 2 vendas
        product.ConfirmSale();
        product.ConfirmSale();
        Assert.True(product.IsInvariantPreserved());

        // 3. Liberar 1 reserva (pagamento falhou)
        product.ReleaseReservation();
        Assert.True(product.IsInvariantPreserved());

        // 4. Reservar mais 3 unidades
        for (int i = 0; i < 3; i++) product.ReserveUnit();
        Assert.True(product.IsInvariantPreserved());

        // 5. Confirmar todas as reservas ativas
        while (product.ReservedUnits > 0)
        {
            product.ConfirmSale();
            Assert.True(product.IsInvariantPreserved());
        }

        // Estado final:
        // Vendidas: 2 + 4 = 6
        // Reservadas: 0
        // Estoque remanescente: 4 (10 - 6)
        Assert.Equal(6, product.SoldUnits);
        Assert.Equal(0, product.ReservedUnits);
        Assert.Equal(4, product.StockQuantity);
        Assert.True(product.ReservedUnits + product.SoldUnits <= initialStock);
        Assert.True(product.IsInvariantPreserved());
    }
}
