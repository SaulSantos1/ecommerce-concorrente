namespace Store.Domain.Entities;

/// <summary>
/// Registro de chave de idempotência na camada de entrada da API (RN07 / RNF06).
/// "Uma mesma chave de idempotência retorna sempre o resultado da primeira execução."
/// </summary>
public class IdempotencyRecord
{
    public string Key { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public Guid OrderId { get; set; }
    public int StatusCode { get; set; }
    public string ResponsePayload { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}
