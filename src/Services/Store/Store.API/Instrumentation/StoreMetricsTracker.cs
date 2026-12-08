namespace Store.API.Instrumentation;

/// <summary>
/// Coletor leve e thread-safe de métricas em memória para instrumentação básica da Fatia 2 (Marco 1).
/// Contabiliza volume de requisições, desfechos de checkout, taxa de erro de servidor (RNF08) e latência média.
/// </summary>
public sealed class StoreMetricsTracker
{
    private long _catalogRequests;
    private long _catalogDurationMicros;

    private long _checkoutAttempts;
    private long _checkoutConfirmed;
    private long _checkoutOutOfStock;
    private long _checkoutPaymentRejected;
    private long _checkoutDurationMicros;

    private long _serverErrors;

    public void RecordCatalogRequest(double durationMs)
    {
        Interlocked.Increment(ref _catalogRequests);
        Interlocked.Add(ref _catalogDurationMicros, (long)(durationMs * 1000));
    }

    public void RecordCheckoutOutcome(string outcome, double durationMs)
    {
        Interlocked.Increment(ref _checkoutAttempts);
        Interlocked.Add(ref _checkoutDurationMicros, (long)(durationMs * 1000));

        switch (outcome)
        {
            case "CONFIRMED":
                Interlocked.Increment(ref _checkoutConfirmed);
                break;
            case "OUT_OF_STOCK":
                Interlocked.Increment(ref _checkoutOutOfStock);
                break;
            case "PAYMENT_REJECTED":
                Interlocked.Increment(ref _checkoutPaymentRejected);
                break;
            case "SERVER_ERROR":
                Interlocked.Increment(ref _serverErrors);
                break;
        }
    }

    public void RecordServerError()
    {
        Interlocked.Increment(ref _serverErrors);
    }

    public void Reset()
    {
        Interlocked.Exchange(ref _catalogRequests, 0);
        Interlocked.Exchange(ref _catalogDurationMicros, 0);
        Interlocked.Exchange(ref _checkoutAttempts, 0);
        Interlocked.Exchange(ref _checkoutConfirmed, 0);
        Interlocked.Exchange(ref _checkoutOutOfStock, 0);
        Interlocked.Exchange(ref _checkoutPaymentRejected, 0);
        Interlocked.Exchange(ref _checkoutDurationMicros, 0);
        Interlocked.Exchange(ref _serverErrors, 0);
    }

    public (long CatalogRequests, long CheckoutAttempts, long CheckoutConfirmed, long CheckoutOutOfStock, long CheckoutPaymentRejected, long ServerErrors, double ServerErrorRatePercent, double AvgCatalogDurationMs, double AvgCheckoutDurationMs) GetSnapshot()
    {
        var catReqs = Interlocked.Read(ref _catalogRequests);
        var catMicros = Interlocked.Read(ref _catalogDurationMicros);
        var chkAttempts = Interlocked.Read(ref _checkoutAttempts);
        var chkConfirmed = Interlocked.Read(ref _checkoutConfirmed);
        var chkOos = Interlocked.Read(ref _checkoutOutOfStock);
        var chkRej = Interlocked.Read(ref _checkoutPaymentRejected);
        var chkMicros = Interlocked.Read(ref _checkoutDurationMicros);
        var srvErr = Interlocked.Read(ref _serverErrors);

        var totalReqs = catReqs + chkAttempts;
        var errRate = totalReqs > 0 ? Math.Round((double)srvErr / totalReqs * 100.0, 4) : 0.0;
        var avgCatMs = catReqs > 0 ? Math.Round((catMicros / 1000.0) / catReqs, 2) : 0.0;
        var avgChkMs = chkAttempts > 0 ? Math.Round((chkMicros / 1000.0) / chkAttempts, 2) : 0.0;

        return (catReqs, chkAttempts, chkConfirmed, chkOos, chkRej, srvErr, errRate, avgCatMs, avgChkMs);
    }
}
