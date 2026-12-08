using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PaymentGateway.API.DTOs;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHttpClient("WebhookSender", client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

var app = builder.Build();

app.UseCors();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Estado em memória do simulador para idempotência por chave (RF03), cancelamento de cobrança (RF04), conciliação diária (RF05) e modos de falha (Marco 3)
var idempotentCharges = new ConcurrentDictionary<string, ProcessPaymentResponse>(StringComparer.OrdinalIgnoreCase);
var settlementLedger = new ConcurrentDictionary<Guid, (string TransactionId, string PaymentMethod, decimal Amount, string Status, DateTimeOffset ProcessedAt)>();
var cancelledOrders = new ConcurrentDictionary<Guid, DateTimeOffset>();
var transientAttemptCounter = new ConcurrentDictionary<Guid, int>();
var simulatorState = new SimulatorRuntimeState();

app.MapGet("/health", () => Results.Ok(new
{
    service = "PaymentGateway.API",
    status = simulatorState.ForceUnavailable503 ? "UnavailableSimulated" : "Healthy",
    idempotentChargesCount = idempotentCharges.Count,
    cancelledChargesCount = cancelledOrders.Count,
    timestamp = DateTime.UtcNow
}));

app.MapPost("/api/payments/simulator/mode", (SimulatorModeRequest modeRequest) =>
{
    simulatorState.ForceUnavailable503 = modeRequest.ForceUnavailable503;
    simulatorState.SimulatedTimeoutMs = modeRequest.SimulatedTimeoutMs;
    simulatorState.ForceAsyncWebhookOnly = modeRequest.ForceAsyncWebhookOnly;
    return Results.Ok(new
    {
        simulatorState.ForceUnavailable503,
        simulatorState.SimulatedTimeoutMs,
        simulatorState.ForceAsyncWebhookOnly
    });
});

app.MapPost("/api/payments/simulator/reset", () =>
{
    idempotentCharges.Clear();
    settlementLedger.Clear();
    cancelledOrders.Clear();
    transientAttemptCounter.Clear();
    simulatorState.ForceUnavailable503 = false;
    simulatorState.SimulatedTimeoutMs = 0;
    simulatorState.ForceAsyncWebhookOnly = false;
    return Results.Ok(new { reset = true });
});

// RF05 / OE5: Exportação do arquivo diário de transações do gateway (CSV) para conciliação
app.MapGet("/api/payments/settlement-file", () =>
{
    var sb = new StringBuilder();
    sb.AppendLine("TransactionId,OrderId,PaymentMethod,Amount,Status,ProcessedAt");
    foreach (var kvp in settlementLedger.OrderBy(k => k.Value.ProcessedAt))
    {
        var rec = kvp.Value;
        sb.AppendLine(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{rec.TransactionId},{kvp.Key},{rec.PaymentMethod},{rec.Amount:F2},{rec.Status},{rec.ProcessedAt:O}"));
    }

    return Results.Text(sb.ToString(), "text/csv", Encoding.UTF8);
})
.WithName("ExportDailySettlementCsv")
.WithSummary("Exporta o arquivo diário de transações do gateway em formato CSV para conciliação (RF05 / OE5)");

// RF04: Cancelamento de intenção de cobrança quando a reserva expira
app.MapPost("/api/payments/{orderId:guid}/cancel", (Guid orderId, ILogger<Program> logger) =>
{
    cancelledOrders[orderId] = DateTimeOffset.UtcNow;
    logger.LogInformation("Intenção de cobrança cancelada junto ao gateway para o pedido expirado {OrderId} (RF04).", orderId);
    return Results.Ok(new
    {
        cancelled = true,
        orderId,
        cancelledAt = cancelledOrders[orderId]
    });
});

app.MapPost("/api/payments/process", async (
    HttpContext httpContext,
    ProcessPaymentRequest request,
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    var name = request.CustomerName ?? string.Empty;
    var email = request.CustomerEmail ?? string.Empty;
    var token = request.PaymentToken ?? "tok_card_visa";

    // 1. Verificar idempotência por chave no gateway (RF03: nova tentativa não gera cobrança duplicada)
    var idempKey = httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault()
                ?? request.IdempotencyKey
                ?? $"order:{request.OrderId}";

    if (idempotentCharges.TryGetValue(idempKey, out var cachedResponse))
    {
        httpContext.Response.Headers["X-Gateway-Idempotent-Replay"] = "true";
        logger.LogInformation("Cobrança idempotente reaproveitada no gateway para chave {IdempKey} (Pedido {OrderId}).", idempKey, request.OrderId);
        return Results.Ok(cachedResponse);
    }

    // 2. Modo de falha de indisponibilidade (HTTP 503) para acionar Disjuntor / Circuit Breaker (RNF09 / RNF10)
    if (simulatorState.ForceUnavailable503
        || email.Contains("unavailable", StringComparison.OrdinalIgnoreCase)
        || email.Contains("circuit", StringComparison.OrdinalIgnoreCase)
        || token.Contains("circuit", StringComparison.OrdinalIgnoreCase))
    {
        logger.LogWarning("Simulando indisponibilidade (503 Service Unavailable) do gateway para pedido {OrderId}.", request.OrderId);
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    // 3. Modo de falha transitória na 1ª tentativa (testa Retry com Idempotency-Key sem cobrança dupla — RF03)
    if (email.Contains("flaky", StringComparison.OrdinalIgnoreCase)
        || token.Contains("flaky", StringComparison.OrdinalIgnoreCase))
    {
        var attempt = transientAttemptCounter.AddOrUpdate(request.OrderId, 1, (_, prev) => prev + 1);
        if (attempt == 1)
        {
            logger.LogWarning("Simulando falha transitória na 1ª tentativa para o pedido {OrderId} (testando Retry idempotente).", request.OrderId);
            return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
        }
    }

    // 4. Modo de falha de Timeout prolongado
    if (simulatorState.SimulatedTimeoutMs > 0 || email.Contains("timeout", StringComparison.OrdinalIgnoreCase))
    {
        var timeoutDelay = simulatorState.SimulatedTimeoutMs > 0 ? simulatorState.SimulatedTimeoutMs : 3000;
        await Task.Delay(timeoutDelay, ct);
        return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
    }

    var delayMs = configuration.GetValue<int>("Simulator:DelayMs", 150);
    if (delayMs > 0)
    {
        await Task.Delay(delayMs, ct);
    }

    if (request.Amount <= 0)
    {
        var invalidResp = new ProcessPaymentResponse(
            Approved: false,
            TransactionId: string.Empty,
            FailureReason: "Valor da cobrança deve ser maior que zero.");
        idempotentCharges[idempKey] = invalidResp;
        return Results.Ok(invalidResp);
    }

    // 5. Modo assíncrono pendente de Webhook / Expiração (ex.: Boleto ou e-mail contendo "pending" / "expire" / "webhook")
    bool isPendingWebhook = simulatorState.ForceAsyncWebhookOnly
                         || email.Contains("pending", StringComparison.OrdinalIgnoreCase)
                         || email.Contains("expire", StringComparison.OrdinalIgnoreCase)
                         || token.Contains("pending", StringComparison.OrdinalIgnoreCase);

    if (isPendingWebhook)
    {
        var pendingTxId = $"chg_pend_{request.OrderId:N}"[..20];
        var pendingResp = new ProcessPaymentResponse(
            Approved: false,
            TransactionId: pendingTxId,
            FailureReason: null,
            IsPendingWebhook: true);
        idempotentCharges[idempKey] = pendingResp;
        logger.LogInformation("Cobrança {TransactionId} registrada em estado pendente de confirmação assíncrona (Webhook/Expiração) para pedido {OrderId}.",
            pendingTxId, request.OrderId);
        return Results.Ok(pendingResp);
    }

    // 6. Regra determinística de recusa pelo emissor (RN06)
    var shouldReject = name.Contains("recusa", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("rejeit", StringComparison.OrdinalIgnoreCase)
                    || email.Contains("recusa", StringComparison.OrdinalIgnoreCase)
                    || email.Contains("rejeit", StringComparison.OrdinalIgnoreCase)
                    || email.Contains("fail", StringComparison.OrdinalIgnoreCase)
                    || token.Contains("recusa", StringComparison.OrdinalIgnoreCase);

    if (shouldReject)
    {
        var rejTxId = $"tx_rej_{request.OrderId:N}"[..18];
        var rejectedResp = new ProcessPaymentResponse(
            Approved: false,
            TransactionId: rejTxId,
            FailureReason: $"Transação ({request.PaymentMethod}) não autorizada pelo emissor.");
        idempotentCharges[idempKey] = rejectedResp;
        settlementLedger[request.OrderId] = (rejTxId, request.PaymentMethod ?? "Card", request.Amount, "Rejected", DateTimeOffset.UtcNow);
        return Results.Ok(rejectedResp);
    }

    // 7. Aprovação determinística com prefixo do meio de pagamento (Card, Pix ou Boleto — RF03)
    var methodPrefix = (request.PaymentMethod ?? "Card").ToLowerInvariant() switch
    {
        "pix" => "tx_pix_",
        "boleto" => "tx_bol_",
        _ => "tx_crd_"
    };
    var transactionId = $"{methodPrefix}{request.OrderId:N}"[..19];
    var approvedResp = new ProcessPaymentResponse(
        Approved: true,
        TransactionId: transactionId,
        FailureReason: null);

    idempotentCharges[idempKey] = approvedResp;
    settlementLedger[request.OrderId] = (transactionId, request.PaymentMethod ?? "Card", request.Amount, "Approved", DateTimeOffset.UtcNow);
    return Results.Ok(approvedResp);
})
.WithName("ProcessPayment")
.WithSummary("Processa cobrança com suporte a 3 meios de pagamento, idempotência por chave e simulação de modos de falha (Marco 3)");

app.Run();

internal sealed class SimulatorRuntimeState
{
    public volatile bool ForceUnavailable503;
    public volatile int SimulatedTimeoutMs;
    public volatile bool ForceAsyncWebhookOnly;
}

public partial class Program { }
