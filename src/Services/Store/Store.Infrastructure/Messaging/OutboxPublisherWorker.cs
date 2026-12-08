namespace Store.Infrastructure.Messaging;

using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Store.Domain.Events;
using Store.Domain.Messaging;
using Store.Domain.Repositories;

/// <summary>
/// Processo em segundo plano que lê a tabela de saída transacional (outbox_messages)
/// e publica os eventos no barramento particionado garantindo perda zero (OE2 / RNF07).
/// </summary>
public sealed class OutboxPublisherWorker : BackgroundService
{
    private readonly IOrderRepository _orderRepository;
    private readonly IPartitionedEventBus _eventBus;
    private readonly ILogger<OutboxPublisherWorker> _logger;
    private readonly SemaphoreSlim _signal = new(0, int.MaxValue);
    private int _didacticDelayMs;

    public int DidacticDelayMs
    {
        get => Volatile.Read(ref _didacticDelayMs);
        set => Volatile.Write(ref _didacticDelayMs, Math.Clamp(value, 0, 5000));
    }

    public OutboxPublisherWorker(
        IOrderRepository orderRepository,
        IPartitionedEventBus eventBus,
        ILogger<OutboxPublisherWorker> logger)
    {
        _orderRepository = orderRepository;
        _eventBus = eventBus;
        _logger = logger;
    }

    /// <summary>
    /// Acorda imediatamente o worker de Outbox após o commit da transação de checkout.
    /// </summary>
    public void NotifyNewMessages()
    {
        try
        {
            if (_signal.CurrentCount < 50)
            {
                _signal.Release();
            }
        }
        catch
        {
            // Ignorar caso o semáforo esteja descartado no shutdown
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int publishedCount = await PublishPendingBatchAsync(stoppingToken);
                if (publishedCount == 0)
                {
                    await _signal.WaitAsync(TimeSpan.FromMilliseconds(40), stoppingToken);
                }
                else
                {
                    // Ceder breve fatia de tempo para permitir acumulação de lote sob rajadas intensas
                    await Task.Delay(TimeSpan.FromMilliseconds(15), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erro no ciclo de varredura do OutboxPublisherWorker.");
                await Task.Delay(TimeSpan.FromMilliseconds(200), stoppingToken);
            }
        }
    }

    public async Task<int> PublishPendingBatchAsync(CancellationToken cancellationToken = default)
    {
        var pending = await _orderRepository.FetchUnprocessedOutboxBatchAsync(batchSize: 500, cancellationToken);
        if (pending.Count == 0)
        {
            return 0;
        }

        var delayMs = DidacticDelayMs;
        if (delayMs > 0)
        {
            await Task.Delay(delayMs, cancellationToken);
        }

        var succeededIds = new List<Guid>(pending.Count);
        foreach (var msg in pending)
        {
            try
            {
                var evt = JsonSerializer.Deserialize<OrderSubmittedEvent>(msg.Payload);
                if (evt is not null)
                {
                    await _eventBus.PublishOrderSubmittedAsync(evt, cancellationToken);
                }

                succeededIds.Add(msg.Id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao publicar mensagem de outbox {OutboxId} do pedido {AggregateId}.", msg.Id, msg.AggregateId);
                await _orderRepository.MarkOutboxFailedAsync(msg.Id, ex.Message, cancellationToken);
            }
        }

        if (succeededIds.Count > 0)
        {
            await _orderRepository.MarkOutboxBatchProcessedAsync(succeededIds, cancellationToken);
        }

        return succeededIds.Count;
    }
}
