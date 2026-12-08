namespace Store.Domain.Repositories;

using Store.Domain.Entities;

/// <summary>
/// Contrato do repositório de produtos para catálogo e controle de disponibilidade (RF01, RF02).
/// </summary>
public interface IProductRepository
{
    /// <summary>
    /// Consulta todos os produtos ofertados e seu estoque remanescente (RF01).
    /// </summary>
    Task<IReadOnlyList<Product>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Consulta um produto específico pelo seu identificador.
    /// </summary>
    Task<Product?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tenta reservar 1 unidade do produto através de uma instrução condicional atômica no banco (RF02).
    /// Retorna true se a reserva foi concedida; false se não houver estoque disponível.
    /// </summary>
    Task<bool> TryReserveStockAsync(Guid productId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Devolve 1 unidade reservada ao estoque disponível (compensação em caso de recusa de pagamento - RN06).
    /// </summary>
    Task ReleaseStockAsync(Guid productId, CancellationToken cancellationToken = default);
}
