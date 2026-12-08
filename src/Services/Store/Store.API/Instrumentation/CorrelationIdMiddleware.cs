namespace Store.API.Instrumentation;

/// <summary>
/// Middleware para propagação de identificador de correlação (X-Correlation-Id) e captura de erros 5xx (RNF08 / RNF13).
/// </summary>
public sealed class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-Id";
    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;
    private readonly StoreMetricsTracker _metrics;

    public CorrelationIdMiddleware(
        RequestDelegate next,
        ILogger<CorrelationIdMiddleware> logger,
        StoreMetricsTracker metrics)
    {
        _next = next;
        _logger = logger;
        _metrics = metrics;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[HeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            correlationId = Guid.NewGuid().ToString("N");
        }

        context.Items[HeaderName] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (_logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            try
            {
                await _next(context);
                if (context.Response.StatusCode >= 500)
                {
                    _metrics.RecordServerError();
                }
            }
            catch (Exception ex)
            {
                _metrics.RecordServerError();
                _logger.LogError(ex, "Erro não tratado durante o processamento da requisição. CorrelationId: {CorrelationId}", correlationId);
                throw;
            }
        }
    }
}
