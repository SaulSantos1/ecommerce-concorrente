namespace Store.Domain.Exceptions;

/// <summary>
/// Exceção que indica esgotamento de estoque para o produto solicitado (RF02 / RN01).
/// Permite retorno tipado de esgotamento, distinto de erros de processamento.
/// </summary>
public class OutOfStockException : DomainException
{
    public Guid ProductId { get; }

    public OutOfStockException(Guid productId)
        : base($"Estoque esgotado para o produto {productId}.")
    {
        ProductId = productId;
    }

    public OutOfStockException(Guid productId, string productName)
        : base($"Estoque esgotado para o produto '{productName}' ({productId}).")
    {
        ProductId = productId;
    }
}
