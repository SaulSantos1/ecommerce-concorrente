namespace Store.Domain.Enums;

/// <summary>
/// Meios de pagamento suportados na integração com o gateway externo (RF03).
/// </summary>
public enum PaymentMethod
{
    Card = 1,
    Pix = 2,
    Boleto = 3
}

public static class PaymentMethodExtensions
{
    public static string NormalizeMethod(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return nameof(PaymentMethod.Card);

        if (raw.Equals("pix", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("transferencia", StringComparison.OrdinalIgnoreCase))
            return nameof(PaymentMethod.Pix);

        if (raw.Equals("boleto", StringComparison.OrdinalIgnoreCase))
            return nameof(PaymentMethod.Boleto);

        return nameof(PaymentMethod.Card);
    }

    /// <summary>
    /// RNF16: Nenhum dado sensível de meio de pagamento é persistido; utiliza-se exclusivamente token fornecido pelo gateway.
    /// Se um valor bruto parecer conter dados sensíveis (ex.: PAN numérico sem prefixo tok_), converte/mascara para token seguro.
    /// </summary>
    public static string SanitizeToken(string? rawToken, string normalizedMethod)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return normalizedMethod switch
            {
                nameof(PaymentMethod.Pix) => "tok_pix_instant",
                nameof(PaymentMethod.Boleto) => "tok_boleto_br",
                _ => "tok_card_visa"
            };
        }

        var trimmed = rawToken.Trim();
        if (trimmed.StartsWith("tok_", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        // Caso alguém envie dígitos de cartão por engano, armazena apenas token opaco (RNF16)
        var suffix = trimmed.Length >= 4 ? trimmed[^4..] : "0000";
        return $"tok_{normalizedMethod.ToLowerInvariant()}_{suffix}";
    }
}
