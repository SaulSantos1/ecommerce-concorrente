namespace Store.API.Security;

using System.Security.Cryptography;
using System.Text;

/// <summary>
/// RNF15 / RF03: Validador de assinatura criptográfica HMAC-SHA256 e janela temporal anti-reapresentação (anti-replay)
/// para notificações assíncronas (Webhooks) do gateway de pagamentos.
/// </summary>
public static class WebhookSignatureValidator
{
    public const string DefaultSecretKey = "Marco3-Coffee-Store-Hmac-Secret-Key-2026";
    public const string SignatureHeaderName = "X-Webhook-Signature";
    public const string TimestampHeaderName = "X-Webhook-Timestamp";
    public const string NotificationIdHeaderName = "X-Webhook-Id";
    public static readonly TimeSpan DefaultToleranceWindow = TimeSpan.FromMinutes(5);

    public static string ComputeSignature(string secretKey, long timestampUnixSeconds, string rawJsonBody)
    {
        var canonicalPayload = $"{timestampUnixSeconds}.{rawJsonBody}";
        var keyBytes = Encoding.UTF8.GetBytes(secretKey);
        var payloadBytes = Encoding.UTF8.GetBytes(canonicalPayload);
        var hashBytes = HMACSHA256.HashData(keyBytes, payloadBytes);
        return $"sha256={Convert.ToHexStringLower(hashBytes)}";
    }

    public static (bool IsValid, string? ErrorCode, string? ErrorMessage) Validate(
        string? providedSignature,
        string? providedTimestampHeader,
        string rawJsonBody,
        string secretKey,
        DateTimeOffset? referenceNow = null,
        TimeSpan? toleranceWindow = null)
    {
        if (string.IsNullOrWhiteSpace(providedSignature) || string.IsNullOrWhiteSpace(providedTimestampHeader))
        {
            return (false, "MISSING_WEBHOOK_AUTH_HEADERS", "Cabeçalhos X-Webhook-Signature e X-Webhook-Timestamp são obrigatórios (RNF15).");
        }

        if (!long.TryParse(providedTimestampHeader.Trim(), out var timestampSeconds))
        {
            return (false, "INVALID_WEBHOOK_TIMESTAMP", "Cabeçalho X-Webhook-Timestamp inválido.");
        }

        var now = referenceNow ?? DateTimeOffset.UtcNow;
        var tolerance = toleranceWindow ?? DefaultToleranceWindow;
        var webhookTime = DateTimeOffset.FromUnixTimeSeconds(timestampSeconds);
        var drift = (now - webhookTime).Duration();

        if (drift > tolerance)
        {
            return (false, "WEBHOOK_TIMESTAMP_OUT_OF_TOLERANCE",
                $"Notificação fora da janela temporal de tolerância ({drift.TotalSeconds:F0}s > {tolerance.TotalSeconds:F0}s) — proteção contra Replay Attack (RNF15).");
        }

        var expectedSignature = ComputeSignature(secretKey, timestampSeconds, rawJsonBody);
        var normalizedProvided = providedSignature.Trim();
        if (!normalizedProvided.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase))
        {
            normalizedProvided = $"sha256={normalizedProvided}";
        }

        var expectedBytes = Encoding.UTF8.GetBytes(expectedSignature.ToLowerInvariant());
        var providedBytes = Encoding.UTF8.GetBytes(normalizedProvided.ToLowerInvariant());

        if (expectedBytes.Length != providedBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
        {
            return (false, "INVALID_WEBHOOK_SIGNATURE", "Assinatura criptográfica HMAC-SHA256 inválida (RNF15).");
        }

        return (true, null, null);
    }
}
