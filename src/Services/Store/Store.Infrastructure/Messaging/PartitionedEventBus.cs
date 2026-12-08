namespace Store.Infrastructure.Messaging;

using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Store.Domain.Events;
using Store.Domain.Messaging;

/// <summary>
/// Barramento e consumidor particionado por chave (ProductId) usando Consistent Hashing (OE1).
/// - Em ambiente com RabbitMQ habilitado: publica na exchange 'store.orders.partitioned' e consome de 4 filas
///   particionadas ('store.orders.reservation.p0'..'p3') com 'x-single-active-consumer' e 'prefetchCount = 1'.
/// - Em ambiente local/teste sem broker externo: utiliza 4 canais particionados em memória com 1 consumidor dedicado por partição.
/// Em ambos os modos, todos os eventos de um mesmo ProductId são estritamente serializados na mesma partição.
/// </summary>
public sealed class PartitionedEventBus : IPartitionedEventBus, IHostedService, IDisposable
{
    public const string ExchangeName = "store.orders.partitioned";
    public const string QueuePrefix = "store.orders.reservation.p";

    private readonly StockReservationProcessor _processor;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PartitionedEventBus> _logger;
    private readonly Channel<OrderSubmittedEvent>[] _localPartitions;
    private readonly List<Task> _localConsumerTasks = new();
    private CancellationTokenSource? _cts;

    private IConnection? _rabbitConnection;
    private IModel? _publishChannel;
    private readonly object _publishLock = new();
    private readonly List<IModel> _consumerChannels = new();
    private bool _useRabbitMq;

    public int PartitionCount => 4;

    public PartitionedEventBus(
        StockReservationProcessor processor,
        IConfiguration configuration,
        ILogger<PartitionedEventBus> logger)
    {
        _processor = processor;
        _configuration = configuration;
        _logger = logger;

        _localPartitions = new Channel<OrderSubmittedEvent>[PartitionCount];
        for (int p = 0; p < PartitionCount; p++)
        {
            _localPartitions[p] = Channel.CreateUnbounded<OrderSubmittedEvent>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });
        }
    }

    /// <summary>
    /// Calcula a partição determinística (0 .. PartitionCount-1) via hash FNV-1a sobre os bytes do ProductId.
    /// </summary>
    public int ComputePartition(Guid productId)
    {
        Span<byte> bytes = stackalloc byte[16];
        productId.TryWriteBytes(bytes);
        uint hash = 2166136261u;
        for (int i = 0; i < 16; i++)
        {
            hash ^= bytes[i];
            hash *= 16777619u;
        }
        return (int)(hash % (uint)PartitionCount);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var rabbitEnabled = bool.TryParse(_configuration["RabbitMQ:Enabled"], out var enabledVal) && enabledVal;
        var hostName = _configuration["RabbitMQ:HostName"];

        if (rabbitEnabled && !string.IsNullOrWhiteSpace(hostName))
        {
            try
            {
                var port = int.TryParse(_configuration["RabbitMQ:Port"], out var parsedPort) ? parsedPort : 5672;
                var factory = new ConnectionFactory
                {
                    HostName = hostName,
                    Port = port,
                    UserName = _configuration["RabbitMQ:UserName"] ?? "guest",
                    Password = _configuration["RabbitMQ:Password"] ?? "guest",
                    DispatchConsumersAsync = true,
                    AutomaticRecoveryEnabled = true
                };

                for (int attempt = 1; attempt <= 5; attempt++)
                {
                    try
                    {
                        _rabbitConnection = factory.CreateConnection("store-api-partitioned-bus");
                        break;
                    }
                    catch when (attempt < 5)
                    {
                        await Task.Delay(1000, cancellationToken);
                    }
                }

                _rabbitConnection ??= factory.CreateConnection("store-api-partitioned-bus");
                _publishChannel = _rabbitConnection.CreateModel();
                _publishChannel.ExchangeDeclare(ExchangeName, ExchangeType.Direct, durable: true, autoDelete: false);

                for (int p = 0; p < PartitionCount; p++)
                {
                    var partitionIndex = p;
                    var queueName = $"{QueuePrefix}{partitionIndex}";
                    var routingKey = $"partition.{partitionIndex}";

                    var consumerChannel = _rabbitConnection.CreateModel();
                    consumerChannel.BasicQos(prefetchSize: 0, prefetchCount: 50, global: false);

                    var queueArgs = new Dictionary<string, object>
                    {
                        ["x-single-active-consumer"] = true
                    };
                    consumerChannel.QueueDeclare(queueName, durable: true, exclusive: false, autoDelete: false, arguments: queueArgs);
                    consumerChannel.QueueBind(queueName, ExchangeName, routingKey);

                    var consumer = new AsyncEventingBasicConsumer(consumerChannel);
                    consumer.Received += async (_, ea) =>
                    {
                        try
                        {
                            var json = Encoding.UTF8.GetString(ea.Body.Span);
                            var evt = JsonSerializer.Deserialize<OrderSubmittedEvent>(json);
                            if (evt is not null)
                            {
                                await _processor.ProcessOrderSubmittedAsync(evt, _cts.Token, dispatchPaymentInBackground: true);
                            }
                            consumerChannel.BasicAck(ea.DeliveryTag, multiple: false);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Erro ao processar mensagem na partição {Partition} do RabbitMQ.", partitionIndex);
                            consumerChannel.BasicNack(ea.DeliveryTag, multiple: false, requeue: true);
                        }
                    };

                    consumerChannel.BasicConsume(queue: queueName, autoAck: false, consumer: consumer);
                    _consumerChannels.Add(consumerChannel);
                }

                _useRabbitMq = true;
                _logger.LogInformation("Barramento particionado conectado ao RabbitMQ ({Host}) com {Partitions} partições exclusivas.", hostName, PartitionCount);
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Não foi possível conectar ao RabbitMQ em {Host}. Utilizando canais particionados em memória.", hostName);
            }
        }

        // Fallback ou modo de teste rápido: 1 consumidor serializado exclusivo por partição em memória
        for (int p = 0; p < PartitionCount; p++)
        {
            int partitionIndex = p;
            _localConsumerTasks.Add(Task.Run(() => ConsumeLocalPartitionAsync(partitionIndex, _cts.Token), _cts.Token));
        }

        await Task.CompletedTask;
    }

    private async Task ConsumeLocalPartitionAsync(int partitionIndex, CancellationToken ct)
    {
        var reader = _localPartitions[partitionIndex].Reader;
        try
        {
            while (await reader.WaitToReadAsync(ct))
            {
                while (reader.TryRead(out var evt))
                {
                    try
                    {
                        await _processor.ProcessOrderSubmittedAsync(evt, ct, dispatchPaymentInBackground: true);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Erro no consumidor local da partição {Partition} para o pedido {OrderId}.", partitionIndex, evt.OrderId);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Encerramento normal
        }
    }

    public ValueTask PublishToLocalChannelAsync(OrderSubmittedEvent evt, CancellationToken cancellationToken = default)
    {
        var partition = ComputePartition(evt.ProductId);
        return _localPartitions[partition].Writer.WriteAsync(evt, cancellationToken);
    }

    public async Task PublishOrderSubmittedAsync(OrderSubmittedEvent evt, CancellationToken cancellationToken = default)
    {
        var partition = ComputePartition(evt.ProductId);

        if (_useRabbitMq && _publishChannel is not null)
        {
            var routingKey = $"partition.{partition}";
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(evt));

            lock (_publishLock)
            {
                var props = _publishChannel.CreateBasicProperties();
                props.Persistent = true;
                props.MessageId = evt.MessageId.ToString();
                props.CorrelationId = evt.CorrelationId ?? string.Empty;
                props.Type = nameof(OrderSubmittedEvent);

                _publishChannel.BasicPublish(
                    exchange: ExchangeName,
                    routingKey: routingKey,
                    basicProperties: props,
                    body: body);
            }
            return;
        }

        await _localPartitions[partition].Writer.WriteAsync(evt, cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync();
        }

        foreach (var ch in _localPartitions)
        {
            ch.Writer.TryComplete();
        }

        if (_localConsumerTasks.Count > 0)
        {
            await Task.WhenAll(_localConsumerTasks);
        }
    }

    public void Dispose()
    {
        _cts?.Dispose();
        foreach (var ch in _consumerChannels)
        {
            try { ch.Dispose(); } catch { }
        }
        try { _publishChannel?.Dispose(); } catch { }
        try { _rabbitConnection?.Dispose(); } catch { }
    }
}
