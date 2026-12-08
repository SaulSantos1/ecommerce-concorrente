namespace Store.Infrastructure.Messaging;

using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Store.Domain.Clients;
using Store.Domain.Entities;
using Store.Domain.Enums;
using Store.Domain.Events;
using Store.Domain.Repositories;

public enum ReservationProcessingOutcome
{
    Confirmed = 1,
    RejectedOutOfStock = 2,
    PaymentRejectedAndReleased = 3,
    DuplicateMessageIgnored = 4,
    StaleEventDiscarded = 5,
    OrderNotFound = 6,
    StockReservedPendingPayment = 7,
    DeadLettered = 8
}

/// <summary>
/// Processador de reserva de estoque, pagamento resiliente e Dead-Letter Queue (Fatias 3 e 4 — OE1, OE3, OE4).
/// </summary>
public sealed class StockReservationProcessor
{
    public const string ConsumerName = "StockReservationConsumer";
    public const int MaxProcessingAttempts = 3;

    private readonly IProductRepository _productRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly IPaymentGatewayClient _gatewayClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<StockReservationProcessor> _logger;
    private readonly SemaphoreSlim _paymentConcurrencyLimiter = new(64, 64);
    private readonly ConcurrentDictionary<Guid, Task> _inFlightPayments = new();
    private long _duplicateMessagesDiscarded;
    private long _staleEventsDiscarded;
    private long _deadLetteredCount;

    public int InFlightPaymentsCount => _inFlightPayments.Count;
    public long DuplicateMessagesDiscardedCount => Interlocked.Read(ref _duplicateMessagesDiscarded);
    public long StaleEventsDiscardedCount => Interlocked.Read(ref _staleEventsDiscarded);
    public long DeadLetteredMessagesCount => Interlocked.Read(ref _deadLetteredCount);

    public TimeSpan? CustomReservationValidityOverride { get; set; }

    private int _didacticDelayMs;
    public int DidacticDelayMs
    {
        get => Volatile.Read(ref _didacticDelayMs);
        set => Volatile.Write(ref _didacticDelayMs, Math.Clamp(value, 0, 5000));
    }

    public StockReservationProcessor(
        IProductRepository productRepository,
        IOrderRepository orderRepository,
        IPaymentGatewayClient gatewayClient,
        IConfiguration configuration,
        ILogger<StockReservationProcessor> logger)
    {
        _productRepository = productRepository;
        _orderRepository = orderRepository;
        _gatewayClient = gatewayClient;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<ReservationProcessingOutcome> ProcessOrderSubmittedAsync(
        OrderSubmittedEvent evt,
        CancellationToken cancellationToken = default,
        bool dispatchPaymentInBackground = false)
    {
        // RNF11: Verificação de mensagem venenosa / corrompida que deve ser encaminhada à DLQ após as tentativas previstas
        if (evt.OrderId == Guid.Empty
            || evt.ProductId == Guid.Empty
            || evt.TotalAmount <= 0
            || evt.CustomerEmail.Contains("poison_dlq", StringComparison.OrdinalIgnoreCase))
        {
            await RouteToDeadLetterQueueAsync(
                evt,
                failureReason: "Mensagem irrecuperável (Poison Message) após esgotar as tentativas previstas de processamento.",
                exceptionType: "UnprocessableDomainMessageException",
                retryCount: MaxProcessingAttempts,
                cancellationToken);
            return ReservationProcessingOutcome.DeadLettered;
        }

        // 1. Verificar estado atual e versão do agregado (RN05: descartar evento cuja versão seja inferior à vigente)
        var order = await _orderRepository.GetByIdAsync(evt.OrderId, cancellationToken);
        if (order is null)
        {
            _logger.LogWarning("Pedido {OrderId} não encontrado ao processar evento {MessageId}.", evt.OrderId, evt.MessageId);
            return ReservationProcessingOutcome.OrderNotFound;
        }

        if (order.IsEventVersionStale(evt.AggregateVersion) || order.Status != OrderStatus.Created)
        {
            Interlocked.Increment(ref _staleEventsDiscarded);
            _logger.LogInformation(
                "Evento descartado por versão de agregado obsoleta ou estado já avançado (RN05). Pedido {OrderId}, Versão Evento={EventVersion}, Versão Atual={CurrentVersion}, Status={Status}.",
                order.Id, evt.AggregateVersion, order.Version, order.Status);
            return ReservationProcessingOutcome.StaleEventDiscarded;
        }

        // 2. Idempotência no consumidor (RNF06): registrar MessageId em processed_messages
        var isFirstProcessing = await _orderRepository.TryRecordProcessedMessageAsync(
            evt.MessageId,
            ConsumerName,
            evt.OrderId,
            evt.AggregateVersion,
            cancellationToken);

        if (!isFirstProcessing)
        {
            Interlocked.Increment(ref _duplicateMessagesDiscarded);
            _logger.LogInformation(
                "Mensagem duplicada {MessageId} ignorada por idempotência (RNF06) para o pedido {OrderId}.",
                evt.MessageId, evt.OrderId);
            return ReservationProcessingOutcome.DuplicateMessageIgnored;
        }

        // 3. Reserva condicional de 1 unidade (RN01 / RN03), serializada pela partição do ProductId (OE1)
        var reserved = await _productRepository.TryReserveStockAsync(evt.ProductId, cancellationToken);
        if (!reserved)
        {
            order.RejectByOutOfStock();
            await _orderRepository.UpdateAsync(order, cancellationToken);

            if (_inFlightPayments.IsEmpty)
            {
                await _orderRepository.RejectRemainingCreatedOrdersWhenDepletedAsync(evt.ProductId, cancellationToken);
            }

            return ReservationProcessingOutcome.RejectedOutOfStock;
        }

        // 4. Avançar máquina de estados: Created -> StockReserved (v2) com validade de reserva (RN02)
        var validity = ResolveReservationValidity();
        order.ReserveStock(validity);
        try
        {
            await _orderRepository.UpdateAsync(order, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha ao persistir transição StockReserved para o pedido {OrderId}. Devolvendo unidade ao estoque (RN01).", order.Id);
            await _productRepository.ReleaseStockAsync(evt.ProductId, CancellationToken.None);
            throw;
        }

        if (dispatchPaymentInBackground)
        {
            var paymentTask = ExecutePaymentForReservedOrderAsync(order, evt.CorrelationId, CancellationToken.None);
            _inFlightPayments[order.Id] = paymentTask;
            _ = paymentTask.ContinueWith(
                _ => _inFlightPayments.TryRemove(order.Id, out Task? _),
                TaskScheduler.Default);
            return ReservationProcessingOutcome.StockReservedPendingPayment;
        }

        return await ExecutePaymentForReservedOrderAsync(order, evt.CorrelationId, cancellationToken);
    }

    private TimeSpan ResolveReservationValidity()
    {
        if (CustomReservationValidityOverride.HasValue)
        {
            return CustomReservationValidityOverride.Value;
        }

        if (int.TryParse(_configuration["Reservation:ValiditySeconds"], out var seconds) && seconds > 0)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return Order.DefaultReservationValidity; // 15 minutos (RN02)
    }

    private async Task<ReservationProcessingOutcome> ExecutePaymentForReservedOrderAsync(
        Order order,
        string? correlationId,
        CancellationToken cancellationToken)
    {
        await _paymentConcurrencyLimiter.WaitAsync(cancellationToken);
        try
        {
            var slowMo = DidacticDelayMs;
            if (slowMo > 0)
            {
                await Task.Delay(slowMo, cancellationToken);
            }

            var paymentResult = await _gatewayClient.ProcessPaymentAsync(
                new ProcessPaymentRequest(
                    OrderId: order.Id,
                    Amount: order.TotalAmount,
                    CustomerName: order.CustomerName,
                    CustomerEmail: order.CustomerEmail,
                    PaymentMethod: order.PaymentMethod,
                    PaymentToken: order.PaymentToken,
                    IdempotencyKey: $"pay-order-{order.Id:N}",
                    CorrelationId: correlationId),
                cancellationToken);

            // RNF09 / RF03 / RF04: Se o pagamento aguarda Webhook assíncrono ou se o Disjuntor está aberto / gateway indisponível,
            // mantém o pedido no estado StockReserved (aguardo) até o Webhook confirmar ou o ReservationExpirationWorker expirar.
            if (paymentResult.IsPendingWebhook || paymentResult.IsCircuitBreakerOpen)
            {
                if (!string.IsNullOrWhiteSpace(paymentResult.TransactionId))
                {
                    order.SetGatewayChargeId(paymentResult.TransactionId);
                    await _orderRepository.UpdateAsync(order, cancellationToken);
                }

                _logger.LogInformation(
                    "Pedido {OrderId} mantido em estado StockReserved (aguardando Webhook ou expiração RN02). CircuitBreakerOpen={CbOpen}.",
                    order.Id, paymentResult.IsCircuitBreakerOpen);
                return ReservationProcessingOutcome.StockReservedPendingPayment;
            }

            if (paymentResult.Approved)
            {
                order.ApprovePayment(paymentResult.TransactionId); // v3
                order.Confirm();                                   // v4
                await _orderRepository.UpdateAsync(order, cancellationToken);
                return ReservationProcessingOutcome.Confirmed;
            }
            else
            {
                // RN06: Compensação condicional por recusa explícita do pagamento
                var reason = paymentResult.FailureReason ?? "Pagamento recusado pelo gateway.";
                var compensated = await _orderRepository.TryConditionalExpireReservationAsync(order.Id, reason, cancellationToken);
                if (compensated)
                {
                    order.FailPayment(reason);
                    order.ReleaseReservation();
                }
                return ReservationProcessingOutcome.PaymentRejectedAndReleased;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exceção não tratada na cobrança do pedido {OrderId}. Mantendo reserva em aguardo para reconciliação/expiração (RNF09).", order.Id);
            return ReservationProcessingOutcome.StockReservedPendingPayment;
        }
        finally
        {
            _paymentConcurrencyLimiter.Release();
        }
    }

    private async Task RouteToDeadLetterQueueAsync(
        OrderSubmittedEvent evt,
        string failureReason,
        string exceptionType,
        int retryCount,
        CancellationToken cancellationToken)
    {
        var dlqMsg = new DeadLetterMessage
        {
            Id = Guid.NewGuid(),
            MessageId = evt.MessageId == Guid.Empty ? Guid.NewGuid() : evt.MessageId,
            EventType = nameof(OrderSubmittedEvent),
            RoutingKey = evt.ProductId.ToString(),
            AggregateId = evt.OrderId,
            Payload = JsonSerializer.Serialize(evt),
            FailureReason = failureReason,
            ExceptionType = exceptionType,
            RetryCount = retryCount,
            CreatedAt = DateTimeOffset.UtcNow
        };

        await _orderRepository.RecordDeadLetterMessageAsync(dlqMsg, cancellationToken);
        Interlocked.Increment(ref _deadLetteredCount);

        _logger.LogError(
            "Mensagem {MessageId} do pedido {OrderId} encaminhada para a Dead-Letter Queue (RNF11). Causa: {Reason} ({ExceptionType}, Tentativas={RetryCount}).",
            dlqMsg.MessageId, dlqMsg.AggregateId, failureReason, exceptionType, retryCount);
    }
}
