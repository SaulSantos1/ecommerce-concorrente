namespace Store.Infrastructure.Clients;

using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Store.Domain.Clients;
using Store.Infrastructure.Resilience;

/// <summary>
/// Cliente HTTP resiliente para o gateway externo de pagamentos (RF03 / RNF09 / RNF10).
/// Implementa:
/// - Idempotência por chave ("Idempotency-Key") em todas as tentativas;
/// - Nova tentativa (Retry) automática para falhas transitórias (5xx / Timeout);
/// - Disjuntor (Circuit Breaker) com abertura por limiar e reabertura gradual (Half-Open);
/// - Degradação graciosa (RNF09): se o gateway estiver indisponível ou o disjuntor aberto, retorna estado de aguardo
///   sem propagar falha em cascata.
/// </summary>
public class HttpPaymentGatewayClient : IPaymentGatewayClient
{
    private readonly HttpClient _httpClient;
    private readonly PaymentGatewayCircuitBreaker _circuitBreaker;
    private readonly ILogger<HttpPaymentGatewayClient> _logger;

    public HttpPaymentGatewayClient(
        HttpClient httpClient,
        PaymentGatewayCircuitBreaker circuitBreaker,
        ILogger<HttpPaymentGatewayClient> logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _circuitBreaker = circuitBreaker ?? throw new ArgumentNullException(nameof(circuitBreaker));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<ProcessPaymentResponse> ProcessPaymentAsync(
        ProcessPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        // 1. Verificar estado do Disjuntor (RNF10)
        if (!_circuitBreaker.TryAllowRequest())
        {
            _logger.LogWarning(
                "Chamada ao gateway suprimida pelo Disjuntor (Circuit Breaker OPEN) para o pedido {OrderId}. Degradação graciosa ativa (RNF09/RNF10).",
                request.OrderId);

            return new ProcessPaymentResponse(
                Approved: false,
                TransactionId: string.Empty,
                FailureReason: "Gateway temporariamente indisponível (Disjuntor Aberto — RNF10). Pedido mantido em aguardo.",
                IsPendingWebhook: true,
                IsCircuitBreakerOpen: true);
        }

        var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? $"pay-order-{request.OrderId:N}"
            : request.IdempotencyKey;

        const int maxAttempts = 2; // 1 tentativa inicial + 1 retry idempotente para falhas transitórias
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var httpReq = new HttpRequestMessage(HttpMethod.Post, "/api/payments/process")
                {
                    Content = JsonContent.Create(request with { IdempotencyKey = idempotencyKey })
                };
                httpReq.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
                if (!string.IsNullOrWhiteSpace(request.CorrelationId))
                {
                    httpReq.Headers.TryAddWithoutValidation("X-Correlation-Id", request.CorrelationId);
                }

                using var response = await _httpClient.SendAsync(httpReq, cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    _circuitBreaker.RecordSuccess();
                    var result = await response.Content.ReadFromJsonAsync<ProcessPaymentResponse>(cancellationToken: cancellationToken);
                    return result ?? new ProcessPaymentResponse(false, string.Empty, "Resposta vazia do gateway de pagamentos.");
                }

                // Erros 5xx ou 408/504 são falhas transitórias de infraestrutura que contam para o disjuntor
                if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.RequestTimeout)
                {
                    _logger.LogWarning(
                        "Gateway retornou falha transitória HTTP {StatusCode} na tentativa {Attempt}/{MaxAttempts} para o pedido {OrderId}.",
                        (int)response.StatusCode, attempt, maxAttempts, request.OrderId);

                    if (attempt < maxAttempts)
                    {
                        await Task.Delay(30, cancellationToken);
                        continue;
                    }

                    _circuitBreaker.RecordFailure();
                    return new ProcessPaymentResponse(
                        Approved: false,
                        TransactionId: string.Empty,
                        FailureReason: $"Gateway indisponível após {maxAttempts} tentativas (HTTP {(int)response.StatusCode}).",
                        IsPendingWebhook: true,
                        IsCircuitBreakerOpen: _circuitBreaker.CurrentState == CircuitBreakerState.Open);
                }

                // Erros 4xx de negócio não abrem o disjuntor
                _circuitBreaker.RecordSuccess();
                return new ProcessPaymentResponse(
                    Approved: false,
                    TransactionId: string.Empty,
                    FailureReason: $"Gateway recusou a requisição (HTTP {(int)response.StatusCode}).");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                _logger.LogWarning(
                    ex,
                    "Exceção de rede/timeout na tentativa {Attempt}/{MaxAttempts} ao chamar gateway para o pedido {OrderId}.",
                    attempt, maxAttempts, request.OrderId);

                if (attempt < maxAttempts && !cancellationToken.IsCancellationRequested)
                {
                    await Task.Delay(30, CancellationToken.None);
                    continue;
                }

                _circuitBreaker.RecordFailure();
                return new ProcessPaymentResponse(
                    Approved: false,
                    TransactionId: string.Empty,
                    FailureReason: "Gateway de pagamentos indisponível ou tempo limite excedido (RNF09).",
                    IsPendingWebhook: true,
                    IsCircuitBreakerOpen: _circuitBreaker.CurrentState == CircuitBreakerState.Open);
            }
        }

        return new ProcessPaymentResponse(
            Approved: false,
            TransactionId: string.Empty,
            FailureReason: "Não foi possível concluir a chamada ao gateway.",
            IsPendingWebhook: true);
    }

    public async Task<bool> CancelChargeAsync(
        Guid orderId,
        string? transactionId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.PostAsync($"/api/payments/{orderId}/cancel", content: null, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Não foi possível notificar cancelamento de cobrança no gateway para o pedido expirado {OrderId}.", orderId);
            return false;
        }
    }
}
