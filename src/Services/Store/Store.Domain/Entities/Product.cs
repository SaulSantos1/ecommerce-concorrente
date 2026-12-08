namespace Store.Domain.Entities;

using Store.Domain.Exceptions;

/// <summary>
/// Entidade de Produto com controle de estoque e garantia da invariante RN01.
/// RN01: "A soma de unidades reservadas e vendidas de um produto nunca excede o estoque cadastrado".
/// </summary>
public class Product
{
    public Guid Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public string Origin { get; private set; } = string.Empty;
    public string Notes { get; private set; } = string.Empty;
    public decimal Price { get; private set; }
    public string ImageUrl { get; private set; } = string.Empty;

    /// <summary>
    /// Estoque remanescente disponível para novas compras.
    /// </summary>
    public int StockQuantity { get; private set; }

    /// <summary>
    /// Estoque base cadastrado originalmente.
    /// </summary>
    public int InitialStock { get; private set; }

    /// <summary>
    /// Unidades com reserva temporária ativa em processo de checkout.
    /// </summary>
    public int ReservedUnits { get; private set; }

    /// <summary>
    /// Unidades com venda confirmada.
    /// </summary>
    public int SoldUnits { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public Product() { }

    public static Product Create(
        Guid id,
        string name,
        string description,
        string origin,
        string notes,
        decimal price,
        string imageUrl,
        int initialStock)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("O ID do produto é obrigatório.", nameof(id));

        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("O nome do produto é obrigatório.", nameof(name));

        if (price < 0)
            throw new ArgumentOutOfRangeException(nameof(price), "O preço não pode ser negativo.");

        if (initialStock < 0)
            throw new ArgumentOutOfRangeException(nameof(initialStock), "O estoque inicial não pode ser negativo.");

        var now = DateTimeOffset.UtcNow;

        return new Product
        {
            Id = id,
            Name = name.Trim(),
            Description = description.Trim(),
            Origin = origin.Trim(),
            Notes = notes.Trim(),
            Price = price,
            ImageUrl = imageUrl.Trim(),
            InitialStock = initialStock,
            StockQuantity = initialStock,
            ReservedUnits = 0,
            SoldUnits = 0,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    /// <summary>
    /// Verifica se a invariante de negócio RN01 é satisfeita.
    /// </summary>
    public bool IsInvariantPreserved()
    {
        // RN01: (reservadas + vendidas) <= estoque cadastrado
        // e consistência: estoque remanescente = estoque inicial - (reservadas + vendidas)
        return (ReservedUnits + SoldUnits) <= InitialStock
               && StockQuantity >= 0
               && StockQuantity == (InitialStock - (ReservedUnits + SoldUnits));
    }

    /// <summary>
    /// Reserva 1 unidade do produto, decrementando a disponibilidade.
    /// </summary>
    public void ReserveUnit()
    {
        if (StockQuantity <= 0)
        {
            throw new OutOfStockException(Id, Name);
        }

        StockQuantity--;
        ReservedUnits++;
        UpdatedAt = DateTimeOffset.UtcNow;

        if (!IsInvariantPreserved())
        {
            throw new InvalidOperationException($"Violação da invariante RN01 ao reservar unidade do produto {Id}.");
        }
    }

    /// <summary>
    /// Confirma a venda de 1 unidade previamente reservada.
    /// </summary>
    public void ConfirmSale()
    {
        if (ReservedUnits <= 0)
        {
            throw new InvalidOperationException($"Não há unidade reservada para confirmar venda no produto {Id}.");
        }

        ReservedUnits--;
        SoldUnits++;
        UpdatedAt = DateTimeOffset.UtcNow;

        if (!IsInvariantPreserved())
        {
            throw new InvalidOperationException($"Violação da invariante RN01 ao confirmar venda do produto {Id}.");
        }
    }

    /// <summary>
    /// Libera 1 unidade previamente reservada, devolvendo-a ao estoque disponível.
    /// </summary>
    public void ReleaseReservation()
    {
        if (ReservedUnits <= 0)
        {
            throw new InvalidOperationException($"Não há reserva ativa para ser liberada no produto {Id}.");
        }

        ReservedUnits--;
        StockQuantity++;
        UpdatedAt = DateTimeOffset.UtcNow;

        if (!IsInvariantPreserved())
        {
            throw new InvalidOperationException($"Violação da invariante RN01 ao liberar reserva do produto {Id}.");
        }
    }
}
