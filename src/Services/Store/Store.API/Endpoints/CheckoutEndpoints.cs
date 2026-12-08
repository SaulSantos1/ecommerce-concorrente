namespace Store.API.Endpoints;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Store.API.DTOs;
using Store.API.Instrumentation;
using Store.API.Security;
using Store.Domain.Clients;
using Store.Domain.Entities;
using Store.Domain.Events;
using Store.Domain.Repositories;
using Store.Infrastructure.Messaging;

public static class CheckoutEndpoints
{
    public const string IdempotencyHeaderName = "Idempotency-Key";
    public const string CheckoutModeHeaderName = "X-Checkout-Mode";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<Guid, (string Name, decimal Price)> ProductMetaCache = new();

    public static void InvalidateProductCache(Guid productId) => ProductMetaCache.TryRemove(productId, out _);

    public static void MapCheckoutEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/checkout")
                       .WithTags("Checkout");

        // Endpoint principal: suporta modo assíncrono (Fatia 3 via header X-Checkout-Mode: async ou query ?mode=async)
        // e preserva compatibilidade com os testes síncronos da Fatia 1 / Marco 1.
        group.MapPost("/", async (
            HttpContext httpContext,
            CheckoutRequest request,
            IProductRepository productRepository,
            IOrderRepository orderRepository,
            IPaymentGatewayClient gatewayClient,
            OutboxPublisherWorker outboxWorker,
            CheckoutRateLimiter rateLimiter,
            StoreMetricsTracker metrics,
            ILogger<Program> logger,
            CancellationToken ct) =>
        {
            var rateLimitResult = CheckRateLimit(httpContext, request, rateLimiter);
            if (rateLimitResult is not null) return rateLimitResult;

            var modeHeader = httpContext.Request.Headers[CheckoutModeHeaderName].FirstOrDefault();
            var preferHeader = httpContext.Request.Headers["Prefer"].FirstOrDefault();
            var modeQuery = httpContext.Request.Query["mode"].FirstOrDefault();

            bool isAsyncMode = string.Equals(modeHeader, "async", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(preferHeader, "respond-async", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(modeQuery, "async", StringComparison.OrdinalIgnoreCase);

            if (isAsyncMode)
            {
                return await ExecuteAsyncCheckout(
                    httpContext, request, productRepository, orderRepository, outboxWorker, metrics, logger, ct);
            }

            return await ExecuteSyncCheckout(
                httpContext, request, productRepository, orderRepository, gatewayClient, metrics, logger, ct);
        })
        .WithName("ProcessCheckout")
        .WithSummary("Realiza checkout suportando Estratégia 1 (Síncrona Transacional) e Estratégia 2 (Assíncrona com Outbox)");

        group.MapPost("/async", async (
            HttpContext httpContext,
            CheckoutRequest request,
            IProductRepository productRepository,
            IOrderRepository orderRepository,
            OutboxPublisherWorker outboxWorker,
            CheckoutRateLimiter rateLimiter,
            StoreMetricsTracker metrics,
            ILogger<Program> logger,
            CancellationToken ct) =>
        {
            var rateLimitResult = CheckRateLimit(httpContext, request, rateLimiter);
            if (rateLimitResult is not null) return rateLimitResult;

            return await ExecuteAsyncCheckout(
                httpContext, request, productRepository, orderRepository, outboxWorker, metrics, logger, ct);
        })
        .WithName("ProcessAsyncCheckout")
        .WithSummary("Estratégia 2 (Fatia 3 — Marco 2): Checkout assíncrono (202 Accepted) com Transactional Outbox, Idempotência e Fila Particionada");

        group.MapPost("/sync", async (
            HttpContext httpContext,
            CheckoutRequest request,
            IProductRepository productRepository,
            IOrderRepository orderRepository,
            IPaymentGatewayClient gatewayClient,
            CheckoutRateLimiter rateLimiter,
            StoreMetricsTracker metrics,
            ILogger<Program> logger,
            CancellationToken ct) =>
        {
            var rateLimitResult = CheckRateLimit(httpContext, request, rateLimiter);
            if (rateLimitResult is not null) return rateLimitResult;

            return await ExecuteSyncCheckout(
                httpContext, request, productRepository, orderRepository, gatewayClient, metrics, logger, ct);
        })
        .WithName("ProcessSyncCheckout")
        .WithSummary("Estratégia 1 (Fatia 1/2 — Marco 1): Checkout síncrono com reserva condicional SQL e cobrança imediata");
    }

    private static IResult? CheckRateLimit(
        HttpContext httpContext,
        CheckoutRequest request,
        CheckoutRateLimiter rateLimiter)
    {
        var originIp = httpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault()
                    ?? httpContext.Connection.RemoteIpAddress?.ToString()
                    ?? "127.0.0.1";

        int? customUserLimit = int.TryParse(httpContext.Request.Headers["X-RateLimit-User-Max"].FirstOrDefault(), out var uMax) ? uMax : null;
        int? customOriginLimit = int.TryParse(httpContext.Request.Headers["X-RateLimit-Origin-Max"].FirstOrDefault(), out var oMax) ? oMax : null;

        var (allowed, dimension, limit) = rateLimiter.TryAcquire(
            request.CustomerEmail ?? string.Empty,
            originIp,
            customUserLimit,
            customOriginLimit);

        if (!allowed)
        {
            return Results.Json(
                new CheckoutErrorResponse(
                    Code: "RATE_LIMIT_EXCEEDED",
                    Message: $"Limite de taxa excedido ({limit} req/min para {dimension}) no endereço de checkout (RNF17).",
                    ProductId: request.ProductId),
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        return null;
    }

    private static async Task<IResult> ExecuteAsyncCheckout(
        HttpContext httpContext,
        CheckoutRequest request,
        IProductRepository productRepository,
        IOrderRepository orderRepository,
        OutboxPublisherWorker outboxWorker,
        StoreMetricsTracker metrics,
        ILogger logger,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();

        if (request.ProductId == Guid.Empty)
        {
            return Results.BadRequest(new CheckoutErrorResponse(
                Code: "INVALID_REQUEST",
                Message: "O identificador do produto é obrigatório."
            ));
        }

        if (string.IsNullOrWhiteSpace(request.CustomerName) || string.IsNullOrWhiteSpace(request.CustomerEmail))
        {
            return Results.BadRequest(new CheckoutErrorResponse(
                Code: "INVALID_REQUEST",
                Message: "Nome e e-mail do comprador são obrigatórios."
            ));
        }

        var idempotencyKey = httpContext.Request.Headers[IdempotencyHeaderName].FirstOrDefault()?.Trim();

        if (!ProductMetaCache.TryGetValue(request.ProductId, out var productMeta))
        {
            var product = await productRepository.GetByIdAsync(request.ProductId, ct);
            if (product is null)
            {
                return Results.NotFound(new CheckoutErrorResponse(
                    Code: "PRODUCT_NOT_FOUND",
                    Message: $"Produto com ID {request.ProductId} não encontrado.",
                    ProductId: request.ProductId
                ));
            }
            productMeta = (product.Name, product.Price);
            ProductMetaCache[request.ProductId] = productMeta;
        }

        var order = Order.Create(
            productId: request.ProductId,
            totalAmount: productMeta.Price,
            customerName: request.CustomerName,
            customerEmail: request.CustomerEmail,
            quantity: 1,
            paymentMethod: request.PaymentMethod,
            paymentToken: request.PaymentToken
        );

        var correlationId = httpContext.Items[CorrelationIdMiddleware.HeaderName]?.ToString()
                         ?? Guid.NewGuid().ToString("N");

        var submittedEvent = new OrderSubmittedEvent(
            MessageId: Guid.NewGuid(),
            OrderId: order.Id,
            ProductId: request.ProductId,
            AggregateVersion: order.Version,
            TotalAmount: order.TotalAmount,
            CustomerName: order.CustomerName,
            CustomerEmail: order.CustomerEmail,
            CorrelationId: correlationId,
            SubmittedAt: order.CreatedAt,
            PaymentMethod: order.PaymentMethod,
            PaymentToken: order.PaymentToken
        );

        var outboxMessage = OutboxMessage.Create(
            aggregateId: order.Id,
            aggregateVersion: order.Version,
            eventType: nameof(OrderSubmittedEvent),
            routingKey: request.ProductId.ToString(),
            payload: JsonSerializer.Serialize(submittedEvent),
            correlationId: correlationId
        );

        var acceptedResponse = new CheckoutAcceptedResponse(
            OrderId: order.Id,
            Status: order.Status.ToString(),
            ProductId: request.ProductId,
            ProductName: productMeta.Name,
            TotalAmount: order.TotalAmount,
            AggregateVersion: order.Version,
            StatusUrl: $"/api/orders/{order.Id}",
            Message: "Solicitação de compra recebida! Reserva de estoque em processamento na fila particionada.",
            PaymentMethod: order.PaymentMethod,
            PaymentToken: order.PaymentToken
        );

        var responseJson = JsonSerializer.Serialize(acceptedResponse, JsonOptions);

        IdempotencyRecord? idempToSave = null;
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var reqHash = Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes($"{request.ProductId}:{request.CustomerName}:{request.CustomerEmail}")));

            idempToSave = new IdempotencyRecord
            {
                Key = idempotencyKey,
                RequestHash = reqHash,
                OrderId = order.Id,
                StatusCode = StatusCodes.Status202Accepted,
                ResponsePayload = responseJson,
                CreatedAt = DateTimeOffset.UtcNow
            };
        }

        var (createdNew, existingIdemp) = await orderRepository.CreateWithOutboxAsync(
            order, outboxMessage, idempToSave, ct);

        if (!createdNew && existingIdemp is not null)
        {
            httpContext.Response.Headers["X-Idempotent-Replay"] = "true";
            sw.Stop();
            metrics.RecordCheckoutOutcome("ACCEPTED_IDEMPOTENT", sw.Elapsed.TotalMilliseconds);
            return Results.Content(existingIdemp.ResponsePayload, "application/json", Encoding.UTF8, existingIdemp.StatusCode);
        }

        // Acordar o publicador do Outbox imediatamente
        outboxWorker.NotifyNewMessages();

        sw.Stop();
        metrics.RecordCheckoutOutcome("ACCEPTED_ASYNC", sw.Elapsed.TotalMilliseconds);

        logger.LogInformation(
            "Pedido {OrderId} aceito de forma assíncrona (202 Accepted) em {ElapsedMs:F2}ms com Outbox {OutboxId}.",
            order.Id, sw.Elapsed.TotalMilliseconds, outboxMessage.Id);

        return Results.Accepted($"/api/orders/{order.Id}", acceptedResponse);
    }

    private static async Task<IResult> ExecuteSyncCheckout(
        HttpContext httpContext,
        CheckoutRequest request,
        IProductRepository productRepository,
        IOrderRepository orderRepository,
        IPaymentGatewayClient gatewayClient,
        StoreMetricsTracker metrics,
        ILogger logger,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        if (request.ProductId == Guid.Empty)
        {
            return Results.BadRequest(new CheckoutErrorResponse(
                Code: "INVALID_REQUEST",
                Message: "O identificador do produto é obrigatório."
            ));
        }

        if (string.IsNullOrWhiteSpace(request.CustomerName) || string.IsNullOrWhiteSpace(request.CustomerEmail))
        {
            return Results.BadRequest(new CheckoutErrorResponse(
                Code: "INVALID_REQUEST",
                Message: "Nome e e-mail do comprador são obrigatórios."
            ));
        }

        var idempotencyKey = httpContext.Request.Headers[IdempotencyHeaderName].FirstOrDefault()?.Trim();
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var existingRecord = await orderRepository.GetIdempotencyRecordAsync(idempotencyKey, ct);
            if (existingRecord is not null)
            {
                httpContext.Response.Headers["X-Idempotent-Replay"] = "true";
                sw.Stop();
                return Results.Content(existingRecord.ResponsePayload, "application/json", Encoding.UTF8, existingRecord.StatusCode);
            }
        }

        // 1. Validar existência do produto
        var product = await productRepository.GetByIdAsync(request.ProductId, ct);
        if (product is null)
        {
            return Results.NotFound(new CheckoutErrorResponse(
                Code: "PRODUCT_NOT_FOUND",
                Message: $"Produto com ID {request.ProductId} não encontrado.",
                ProductId: request.ProductId
            ));
        }

        // 2. Reserva atômica condicional no banco (RF02 / RN01)
        var reserved = await productRepository.TryReserveStockAsync(request.ProductId, ct);
        if (!reserved)
        {
            logger.LogWarning("Checkout rejeitado por esgotamento de estoque para o produto {ProductId} ({ProductName})", 
                product.Id, product.Name);

            sw.Stop();
            metrics.RecordCheckoutOutcome("OUT_OF_STOCK", sw.Elapsed.TotalMilliseconds);
            return Results.UnprocessableEntity(new CheckoutErrorResponse(
                Code: "OUT_OF_STOCK",
                Message: $"Estoque esgotado para o produto '{product.Name}'.",
                ProductId: product.Id
            ));
        }

        // 3. Criar pedido no domínio (RN03: 1 unidade) e avançar máquina de estados
        var order = Order.Create(
            productId: product.Id,
            totalAmount: product.Price,
            customerName: request.CustomerName,
            customerEmail: request.CustomerEmail,
            quantity: 1,
            paymentMethod: request.PaymentMethod,
            paymentToken: request.PaymentToken
        );

        order.ReserveStock(); // Created -> StockReserved
        await orderRepository.CreateAsync(order, ct);
        logger.LogInformation("Pedido {OrderId} criado com estoque reservado para o produto {ProductId}", 
            order.Id, product.Id);

        // 4. Chamada síncrona ao gateway simulado de pagamento
        var paymentRequest = new ProcessPaymentRequest(
            OrderId: order.Id,
            Amount: order.TotalAmount,
            CustomerName: order.CustomerName,
            CustomerEmail: order.CustomerEmail,
            PaymentMethod: order.PaymentMethod,
            PaymentToken: order.PaymentToken,
            IdempotencyKey: idempotencyKey ?? $"sync-order-{order.Id:N}"
        );

        var paymentResult = await gatewayClient.ProcessPaymentAsync(paymentRequest, ct);

        // 5. Avaliação do resultado do pagamento
        if (paymentResult.Approved)
        {
            order.ApprovePayment(paymentResult.TransactionId); // StockReserved -> PaymentApproved
            order.Confirm();                                   // PaymentApproved -> Confirmed
            await orderRepository.UpdateAsync(order, ct);

            logger.LogInformation("Pedido {OrderId} confirmado com sucesso. Transação: {TransactionId}", 
                order.Id, paymentResult.TransactionId);

            sw.Stop();
            metrics.RecordCheckoutOutcome("CONFIRMED", sw.Elapsed.TotalMilliseconds);
            return Results.Ok(new CheckoutSuccessResponse(
                OrderId: order.Id,
                Status: order.Status.ToString(),
                ProductId: product.Id,
                ProductName: product.Name,
                TotalAmount: order.TotalAmount,
                TransactionId: paymentResult.TransactionId,
                Message: "Compra realizada e confirmada com sucesso!",
                PaymentMethod: order.PaymentMethod
            ));
        }
        else
        {
            // Caminho de recusa (RN06): pagamento recusado implica liberação da reserva associada
            var failureReason = paymentResult.FailureReason ?? "Pagamento não autorizado.";
            order.FailPayment(failureReason);   // StockReserved -> PaymentFailed
            order.ReleaseReservation();         // PaymentFailed -> ReservationReleased

            // Compensação: devolver a unidade reservada ao estoque disponível
            await productRepository.ReleaseStockAsync(product.Id, ct);
            await orderRepository.UpdateAsync(order, ct);

            logger.LogWarning("Pedido {OrderId} cancelado. Motivo: {Reason}. Estoque liberado por compensação.", 
                order.Id, failureReason);

            sw.Stop();
            metrics.RecordCheckoutOutcome("PAYMENT_REJECTED", sw.Elapsed.TotalMilliseconds);
            return Results.UnprocessableEntity(new CheckoutErrorResponse(
                Code: "PAYMENT_REJECTED",
                Message: $"Pagamento recusado: {failureReason}",
                OrderId: order.Id,
                ProductId: product.Id
            ));
        }
    }
}
