using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Store.IntegrationTests.Fixtures;

/// <summary>
/// HttpMessageHandler que intercepta chamadas ao PaymentGateway.API em testes de integração,
/// reproduzindo idempotência por chave (RF03), 3 meios de pagamento (Card/Pix/Boleto),
/// cancelamento de intenção de cobrança (RF04) e os modos determinísticos de falha do Marco 3.
/// </summary>
public class SimulatedPaymentGatewayHandler : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, string> _idempotentResponses = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Guid, int> _attemptsByOrder = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _cancelledOrders = new();
    private readonly ConcurrentDictionary<Guid, string> _correlationIdsByOrder = new();

    public IReadOnlyDictionary<Guid, DateTimeOffset> CancelledOrders => _cancelledOrders;
    public IReadOnlyDictionary<Guid, string> CorrelationIdsByOrder => _correlationIdsByOrder;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;

        // RF04: Endpoint de cancelamento de intenção de cobrança quando reserva expira
        if (request.Method == HttpMethod.Post && path.EndsWith("/cancel", StringComparison.OrdinalIgnoreCase))
        {
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length >= 3 && Guid.TryParse(segments[^2], out var cancelledOrderId))
            {
                _cancelledOrders[cancelledOrderId] = DateTimeOffset.UtcNow;
            }

            var cancelBody = JsonSerializer.Serialize(new { cancelled = true });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(cancelBody, Encoding.UTF8, "application/json")
            };
        }

        if (path.EndsWith("/api/payments/process", StringComparison.OrdinalIgnoreCase))
        {
            var content = request.Content != null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : "{}";

            using var doc = JsonDocument.Parse(content);
            var root = doc.RootElement;

            var orderId = root.TryGetProperty("orderId", out var orderProp) && orderProp.TryGetGuid(out var parsedGuid)
                ? parsedGuid
                : Guid.Empty;
            var amount = root.TryGetProperty("amount", out var amountProp) ? amountProp.GetDecimal() : 0m;
            var customerName = root.TryGetProperty("customerName", out var nameProp) ? nameProp.GetString() ?? "" : "";
            var customerEmail = root.TryGetProperty("customerEmail", out var emailProp) ? emailProp.GetString() ?? "" : "";
            var paymentMethod = root.TryGetProperty("paymentMethod", out var methodProp) ? methodProp.GetString() ?? "Card" : "Card";
            var paymentToken = root.TryGetProperty("paymentToken", out var tokenProp) ? tokenProp.GetString() ?? "tok_card_visa" : "tok_card_visa";

            var idempKey = request.Headers.TryGetValues("Idempotency-Key", out var headerVals)
                ? headerVals.FirstOrDefault()
                : (root.TryGetProperty("idempotencyKey", out var idempProp) ? idempProp.GetString() : null);

            var correlationId = request.Headers.TryGetValues("X-Correlation-Id", out var corrVals)
                ? corrVals.FirstOrDefault()
                : (root.TryGetProperty("correlationId", out var corrProp) ? corrProp.GetString() : null);

            if (orderId != Guid.Empty && !string.IsNullOrWhiteSpace(correlationId))
            {
                _correlationIdsByOrder[orderId] = correlationId!;
            }

            // 1. Modo indisponível (HTTP 503) para acionar o Disjuntor / Circuit Breaker (RNF09 / RNF10)
            if (customerEmail.Contains("unavailable", StringComparison.OrdinalIgnoreCase)
                || customerEmail.Contains("circuit", StringComparison.OrdinalIgnoreCase)
                || paymentToken.Contains("circuit", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("{\"error\":\"Gateway Unavailable\"}", Encoding.UTF8, "application/json")
                };
            }

            // 2. Modo falha transitória na 1ª tentativa (testa Retry com Idempotency-Key — RF03)
            var attempt = _attemptsByOrder.AddOrUpdate(orderId, 1, (_, prev) => prev + 1);
            if ((customerEmail.Contains("flaky", StringComparison.OrdinalIgnoreCase)
                 || paymentToken.Contains("flaky", StringComparison.OrdinalIgnoreCase))
                && attempt == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.GatewayTimeout)
                {
                    Content = new StringContent("{\"error\":\"Gateway Timeout on attempt 1\"}", Encoding.UTF8, "application/json")
                };
            }

            // 3. Idempotência por chave no gateway (RF03): retorna exatamente a mesma transação sem cobrar duas vezes
            if (!string.IsNullOrWhiteSpace(idempKey) && _idempotentResponses.TryGetValue(idempKey, out var cachedJson))
            {
                var replayMsg = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(cachedJson, Encoding.UTF8, "application/json")
                };
                replayMsg.Headers.TryAddWithoutValidation("X-Gateway-Idempotent-Replay", "true");
                return replayMsg;
            }

            if (amount <= 0)
            {
                var failureBody = JsonSerializer.Serialize(new
                {
                    approved = false,
                    transactionId = string.Empty,
                    failureReason = "Valor da cobrança deve ser maior que zero.",
                    isPendingWebhook = false,
                    isCircuitBreakerOpen = false
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(failureBody, Encoding.UTF8, "application/json")
                };
            }

            // 4. Modo assíncrono pendente de confirmação via Webhook ou Expiração (RN02 / RF03 / RF04)
            if (customerEmail.Contains("pending", StringComparison.OrdinalIgnoreCase)
                || customerEmail.Contains("expire", StringComparison.OrdinalIgnoreCase)
                || paymentToken.Contains("pending", StringComparison.OrdinalIgnoreCase))
            {
                var pendingJson = JsonSerializer.Serialize(new
                {
                    approved = false,
                    transactionId = $"chg_pend_{orderId:N}"[..20],
                    failureReason = (string?)null,
                    isPendingWebhook = true,
                    isCircuitBreakerOpen = false
                });

                if (!string.IsNullOrWhiteSpace(idempKey))
                {
                    _idempotentResponses[idempKey] = pendingJson;
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(pendingJson, Encoding.UTF8, "application/json")
                };
            }

            // 5. Regra determinística de recusa pelo emissor (RN06)
            var shouldReject = customerName.Contains("recusa", StringComparison.OrdinalIgnoreCase)
                            || customerName.Contains("rejeit", StringComparison.OrdinalIgnoreCase)
                            || customerEmail.Contains("recusa", StringComparison.OrdinalIgnoreCase)
                            || customerEmail.Contains("rejeit", StringComparison.OrdinalIgnoreCase)
                            || customerEmail.Contains("fail", StringComparison.OrdinalIgnoreCase)
                            || paymentToken.Contains("recusa", StringComparison.OrdinalIgnoreCase);

            if (shouldReject)
            {
                var failureBody = JsonSerializer.Serialize(new
                {
                    approved = false,
                    transactionId = string.Empty,
                    failureReason = "Transação não autorizada pela emissora do cartão (saldo insuficiente ou cartão bloqueado).",
                    isPendingWebhook = false,
                    isCircuitBreakerOpen = false
                });

                if (!string.IsNullOrWhiteSpace(idempKey))
                {
                    _idempotentResponses[idempKey] = failureBody;
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(failureBody, Encoding.UTF8, "application/json")
                };
            }

            // 6. Sucesso determinístico com prefixo do meio de pagamento (Card, Pix ou Boleto — RF03)
            var prefix = paymentMethod.ToLowerInvariant() switch
            {
                "pix" => "tx_pix_",
                "boleto" => "tx_bol_",
                _ => "tx_sim_"
            };

            var successBody = JsonSerializer.Serialize(new
            {
                approved = true,
                transactionId = $"{prefix}{Guid.NewGuid():N}"[..18],
                failureReason = (string?)null,
                isPendingWebhook = false,
                isCircuitBreakerOpen = false
            });

            if (!string.IsNullOrWhiteSpace(idempKey))
            {
                _idempotentResponses[idempKey] = successBody;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(successBody, Encoding.UTF8, "application/json")
            };
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
