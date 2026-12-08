namespace Store.Domain.Enums;

/// <summary>
/// RF05: As 5 categorias oficiais de classificação do processo de conciliação diária por arquivo.
/// </summary>
public enum ReconciliationCategory
{
    /// <summary>
    /// Conciliado: Registro presente na base da loja e no arquivo do gateway com valor e situação equivalentes.
    /// </summary>
    Matched = 1,

    /// <summary>
    /// Ausente na base: Transação consta no arquivo diário do gateway, mas o pedido não existe na base própria da loja.
    /// </summary>
    MissingInStore = 2,

    /// <summary>
    /// Ausente no arquivo: Pedido consta na base transacional própria da loja, mas não consta no arquivo diário do gateway.
    /// </summary>
    MissingInFile = 3,

    /// <summary>
    /// Valor divergente: Registro existe em ambos, mas o valor financeiro no arquivo do gateway diverge do valor do pedido na loja.
    /// </summary>
    AmountMismatch = 4,

    /// <summary>
    /// Situação divergente: Registro existe em ambos com o mesmo valor, mas o status na loja diverge do status no gateway.
    /// </summary>
    StatusMismatch = 5
}
