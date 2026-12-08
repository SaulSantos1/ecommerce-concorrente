namespace Store.Infrastructure.Messaging;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Store.Domain.Clients;
using Store.Domain.Repositories;

/// <summary>
/// OE4 / RF04 / RN02: Worker em segundo plano que expira reservas não confirmadas após o vencimento do prazo,
/// libera condicionalmente a unidade de volta ao estoque disponível (sem devolução duplicada) e
/// cancela a intenção de cobrança correspondente junto ao gateway de pagamentos.
/// </summary>
public sealed class ReservationExpirationWorker : BackgroundService
{
    private readonly IOrderRepository _orderRepository;
    private readonly IPaymentGatewayClient _gatewayClient;
    private readonly ILogger<ReservationExpirationWorker> _logger;
    private long _expiredAndCompensatedCount;

    public long ExpiredAndCompensatedCount => Interlocked.Read(ref _expiredAndCompensatedCount);

    public ReservationExpirationWorker(
        IOrderRepository orderRepository,
        IPaymentGatewayClient gatewayClient,
        ILogger<ReservationExpirationWorker> logger)
    {
        _orderRepository = orderRepository;
        _gatewayClient = gatewayClient;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ExpireOverdueReservationsAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erro durante varredura do ReservationExpirationWorker.");
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }

    /// <summary>
    /// Executa um ciclo de verificação e compensação condicional das reservas expiradas (RF04).
    /// Retorna a quantidade de reservas efetivamente expiradas e devolvidas ao estoque neste ciclo.
    /// </summary>
    public async Task<int> ExpireOverdueReservationsAsync(
        DateTimeOffset? referenceNow = null,
        CancellationToken cancellationToken = default)
    {
        var now = referenceNow ?? DateTimeOffset.UtcNow;
        var expiredOrders = await _orderRepository.FetchExpiredReservedOrdersAsync(now, batchSize: 100, cancellationToken);
        if (expiredOrders.Count == 0)
        {
            return 0;
        }

        int compensatedInBatch = 0;
        foreach (var order in expiredOrders)
        {
            var reason = "Reserva expirada após vencimento do prazo sem confirmação de pagamento (RN02 / RF04). Estoque liberado por compensação.";
            var expired = await _orderRepository.TryConditionalExpireReservationAsync(order.Id, reason, cancellationToken);
            if (!expired)
            {
                // Estado já havia sido alterado concorrentemente (ex.: confirmado via Webhook no mesmo instante)
                continue;
            }

            compensatedInBatch++;
            Interlocked.Increment(ref _expiredAndCompensatedCount);

            // RF04: "a intenção de cobrança correspondente é cancelada junto ao gateway"
            await _gatewayClient.CancelChargeAsync(order.Id, order.GatewayChargeId, cancellationToken);

            _logger.LogInformation(
                "Reserva do pedido {OrderId} (Produto {ProductId}) expirada e compensada com sucesso (RF04 / RN02). Unidade devolvida ao estoque.",
                order.Id, order.ProductId);
        }

        return compensatedInBatch;
    }
}
