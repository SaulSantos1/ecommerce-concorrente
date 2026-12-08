using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Store.API.DTOs;
using Store.API.Security;
using Store.Domain.Events;
using Store.Domain.Repositories;
using Store.Infrastructure.Messaging;
using Store.Infrastructure.Resilience;
using Store.IntegrationTests.Fixtures;

namespace Store.IntegrationTests;

/// <summary>
/// Fatia 4 (Semanas 10 e 11 — Marco 3): Validação automatizada e determinística dos 7 Modos de Falha
/// (OE3, OE4, RF03, RF04, RN02, RN05, RN06, RNF09, RNF10, RNF11, RNF15, RNF16).
/// </summary>
[Collection("StoreApiCollection")]
public class Marco3FailureModesTests
{
    private readonly HttpClient _client;
    private readonly StoreApiFactory _factory;

    public Marco3FailureModesTests(StoreApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Mode1_ThreePaymentMethods_TokenSanitization_And_PaymentRejectionCompensation_RF03_RNF16_RN06()
    {
        // Arrange
        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 4,
            Name: "Microlote Marco 3 — Meios de Pagamento e Tokenização",
            Price: 64.00m
        ));

        // Act 1: Compra via PIX e via Boleto enviando número bruto que deve ser sanitizado em token opaco (RNF16)
        var pixRes = await _client.PostAsJsonAsync("/api/checkout/async", new CheckoutRequest(
            ProductId: productId,
            CustomerName: "Saul Santos",
            CustomerEmail: "saulmarinho+pix@example.com.br",
            PaymentMethod: "Pix",
            PaymentToken: "tok_pix_instant"
        ));
        var pixAccepted = await pixRes.Content.ReadFromJsonAsync<CheckoutAcceptedResponse>();
        Assert.NotNull(pixAccepted);
        Assert.Equal("Pix", pixAccepted.PaymentMethod);
        Assert.Equal("tok_pix_instant", pixAccepted.PaymentToken);

        var rawCardRes = await _client.PostAsJsonAsync("/api/checkout/async", new CheckoutRequest(
            ProductId: productId,
            CustomerName: "Saul Santos",
            CustomerEmail: "saulmarinho+card@example.com.br",
            PaymentMethod: "Card",
            PaymentToken: "4111222233334444" // Deve ser sanitizado para tok_card_4444 (RNF16)
        ));
        var cardAccepted = await rawCardRes.Content.ReadFromJsonAsync<CheckoutAcceptedResponse>();
        Assert.NotNull(cardAccepted);
        Assert.Equal("tok_card_4444", cardAccepted.PaymentToken);

        // Act 2: Compra recusada pelo emissor (RN06)
        var rejRes = await _client.PostAsJsonAsync("/api/checkout/async", new CheckoutRequest(
            ProductId: productId,
            CustomerName: "Saul Santos",
            CustomerEmail: "recusa@example.com.br",
            PaymentMethod: "Card",
            PaymentToken: "tok_card_recusa"
        ));
        var rejAccepted = await rejRes.Content.ReadFromJsonAsync<CheckoutAcceptedResponse>();
        Assert.NotNull(rejAccepted);

        await WaitForTerminalOrderAsync(pixAccepted.OrderId);
        await WaitForTerminalOrderAsync(cardAccepted.OrderId);
        var rejOrder = await WaitForTerminalOrderAsync(rejAccepted.OrderId);

        Assert.Equal("ReservationReleased", rejOrder.Status);

        var audit = await _client.GetFromJsonAsync<StockInvariantAuditResponse>($"/api/diagnostics/invariant/{productId}?initialStock=4");
        Assert.NotNull(audit);
        Assert.Equal(2, audit.ConfirmedOrders);
        Assert.Equal(1, audit.ReservationReleasedOrders);
        Assert.Equal(2, audit.CurrentStock);
        Assert.True(audit.InvariantRN01Valid);
    }

    [Fact]
    public async Task Mode2_GatewayTransientTimeout_RetriesWithIdempotencyKey_AndConfirmsWithoutDoubleCharge_RF03()
    {
        // Arrange: e-mail contendo "flaky" falha com 504 GatewayTimeout na 1ª tentativa e aprova na 2ª tentativa
        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 2,
            Name: "Microlote Marco 3 — Retry Idempotente",
            Price: 58.00m
        ));

        var res = await _client.PostAsJsonAsync("/api/checkout/async", new CheckoutRequest(
            ProductId: productId,
            CustomerName: "Saul Santos",
            CustomerEmail: "saulmarinho+flaky@example.com.br",
            PaymentMethod: "Card",
            PaymentToken: "tok_card_flaky"
        ));

        var accepted = await res.Content.ReadFromJsonAsync<CheckoutAcceptedResponse>();
        Assert.NotNull(accepted);

        var finalOrder = await WaitForTerminalOrderAsync(accepted.OrderId);
        Assert.Equal("Confirmed", finalOrder.Status);

        var audit = await _client.GetFromJsonAsync<StockInvariantAuditResponse>($"/api/diagnostics/invariant/{productId}?initialStock=2");
        Assert.NotNull(audit);
        Assert.Equal(1, audit.ConfirmedOrders);
        Assert.Equal(1, audit.CurrentStock);
        Assert.True(audit.InvariantRN01Valid);
    }

    [Fact]
    public async Task Mode3_GatewayUnavailable_OpensCircuitBreaker_SuppressesCalls_AndAcceptsOrdersGracefully_RNF09_RNF10()
    {
        // Arrange
        var circuitBreaker = _factory.Services.GetRequiredService<PaymentGatewayCircuitBreaker>();
        circuitBreaker.Reset();
        circuitBreaker.FailureThreshold = 2;
        circuitBreaker.BreakDuration = TimeSpan.FromSeconds(30);

        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 5,
            Name: "Microlote Marco 3 — Disjuntor e Degradação Graciosa",
            Price: 62.00m
        ));

        try
        {
            // Act: enviar 4 pedidos enquanto o gateway responde 503 ("unavailable")
            var acceptedOrders = new List<Guid>();
            for (int i = 1; i <= 4; i++)
            {
                var res = await _client.PostAsJsonAsync("/api/checkout/async", new CheckoutRequest(
                    ProductId: productId,
                    CustomerName: $"Saul Santos #{i}",
                    CustomerEmail: $"unavailable+{i}@example.com.br"
                ));

                // RNF09: Com o gateway indisponível, o sistema continua aceitando pedidos sem falha em cascata (202 Accepted)
                Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
                var body = await res.Content.ReadFromJsonAsync<CheckoutAcceptedResponse>();
                Assert.NotNull(body);
                acceptedOrders.Add(body.OrderId);

                await WaitForOrderStatusAsync(body.OrderId, "StockReserved");
            }

            // RNF10 / Seção 11.1: O Disjuntor abriu após as 2 primeiras falhas e suprimiu as chamadas seguintes!
            Assert.Equal(CircuitBreakerState.Open, circuitBreaker.CurrentState);
            Assert.True(circuitBreaker.SuppressedCallsCount >= 2);

            var audit = await _client.GetFromJsonAsync<StockInvariantAuditResponse>($"/api/diagnostics/invariant/{productId}?initialStock=5");
            Assert.NotNull(audit);
            Assert.Equal(4, audit.ActiveStockReservedOrders);
            Assert.Equal(1, audit.CurrentStock);
            Assert.True(audit.InvariantRN01Valid);
        }
        finally
        {
            circuitBreaker.FailureThreshold = 3;
            circuitBreaker.BreakDuration = TimeSpan.FromSeconds(10);
            circuitBreaker.Reset();
        }
    }

    [Fact]
    public async Task Mode4_And_Mode5_WebhookHmacAuthentication_AntiReplay_And_DuplicateIdempotency_RF03_RNF15_RNF06()
    {
        // Arrange: Criar pedido que fica em StockReserved aguardando Webhook ("pending")
        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 3,
            Name: "Microlote Marco 3 — Webhook HMAC e Anti-Replay",
            Price: 65.00m
        ));

        var res = await _client.PostAsJsonAsync("/api/checkout/async", new CheckoutRequest(
            ProductId: productId,
            CustomerName: "Saul Santos",
            CustomerEmail: "pending_webhook@example.com.br",
            PaymentMethod: "Pix",
            PaymentToken: "tok_pix_pending"
        ));
        var accepted = await res.Content.ReadFromJsonAsync<CheckoutAcceptedResponse>();
        Assert.NotNull(accepted);

        var reservedOrder = await WaitForOrderStatusAsync(accepted.OrderId, "StockReserved");
        Assert.Equal("StockReserved", reservedOrder.Status);

        var notificationId = Guid.NewGuid();
        var webhookPayload = new PaymentWebhookRequest(
            NotificationId: notificationId,
            OrderId: accepted.OrderId,
            TransactionId: "tx_pix_webhook_001",
            PaymentMethod: "Pix",
            Amount: 65.00m,
            Approved: true,
            FailureReason: null,
            AggregateVersion: reservedOrder.Version
        );
        var rawJson = JsonSerializer.Serialize(webhookPayload);

        // Modo 4A: Assinatura HMAC inválida -> 401 Unauthorized (RNF15)
        using (var invalidSigReq = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/payment")
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
        })
        {
            var nowTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            invalidSigReq.Headers.Add(WebhookSignatureValidator.TimestampHeaderName, nowTs.ToString());
            invalidSigReq.Headers.Add(WebhookSignatureValidator.SignatureHeaderName, "sha256=0000000000000000000000000000000000000000000000000000000000000000");

            var invalidSigRes = await _client.SendAsync(invalidSigReq);
            Assert.Equal(HttpStatusCode.Unauthorized, invalidSigRes.StatusCode);
        }

        // Modo 4B: Timestamp expirado (Replay Attack de 15 minutos atrás) -> 401 Unauthorized (RNF15)
        using (var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/payment")
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
        })
        {
            var oldTs = DateTimeOffset.UtcNow.AddMinutes(-15).ToUnixTimeSeconds();
            var validSigForOldTs = WebhookSignatureValidator.ComputeSignature(
                WebhookSignatureValidator.DefaultSecretKey, oldTs, rawJson);
            replayReq.Headers.Add(WebhookSignatureValidator.TimestampHeaderName, oldTs.ToString());
            replayReq.Headers.Add(WebhookSignatureValidator.SignatureHeaderName, validSigForOldTs);

            var replayRes = await _client.SendAsync(replayReq);
            Assert.Equal(HttpStatusCode.Unauthorized, replayRes.StatusCode);
        }

        // Modo 5A: Webhook autenticado válido -> 200 OK ("Confirmed")
        var validTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var validSig = WebhookSignatureValidator.ComputeSignature(
            WebhookSignatureValidator.DefaultSecretKey, validTs, rawJson);

        using (var validReq = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/payment")
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
        })
        {
            validReq.Headers.Add(WebhookSignatureValidator.TimestampHeaderName, validTs.ToString());
            validReq.Headers.Add(WebhookSignatureValidator.SignatureHeaderName, validSig);

            var validRes = await _client.SendAsync(validReq);
            Assert.Equal(HttpStatusCode.OK, validRes.StatusCode);
            var body = await validRes.Content.ReadFromJsonAsync<PaymentWebhookResponse>();
            Assert.NotNull(body);
            Assert.Equal(nameof(WebhookNotificationOutcome.Confirmed), body.Outcome);
        }

        // Modo 5B: Reentrega duplicada do MESMO Webhook -> 200 OK ("DuplicateIgnored") sem efeito duplicado (RF03 / RNF06)
        using (var dupReq = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/payment")
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
        })
        {
            dupReq.Headers.Add(WebhookSignatureValidator.TimestampHeaderName, validTs.ToString());
            dupReq.Headers.Add(WebhookSignatureValidator.SignatureHeaderName, validSig);

            var dupRes = await _client.SendAsync(dupReq);
            Assert.Equal(HttpStatusCode.OK, dupRes.StatusCode);
            var body = await dupRes.Content.ReadFromJsonAsync<PaymentWebhookResponse>();
            Assert.NotNull(body);
            Assert.Equal(nameof(WebhookNotificationOutcome.DuplicateIgnored), body.Outcome);
        }

        var confirmedOrder = await _client.GetFromJsonAsync<OrderStatusResponse>($"/api/orders/{accepted.OrderId}");
        Assert.NotNull(confirmedOrder);
        Assert.Equal("Confirmed", confirmedOrder.Status);
    }

    [Fact]
    public async Task Mode6_And_Mode7_ReservationExpiration_ConditionalCompensation_OutOfOrderWebhook_And_DeadLetterQueue_RF04_RN02_RN05_RNF11()
    {
        // Arrange: Configurar validade curta de reserva (100ms) para testar expiração determinística (RN02 / RF04)
        var processor = _factory.Services.GetRequiredService<StockReservationProcessor>();
        var expirationWorker = _factory.Services.GetRequiredService<ReservationExpirationWorker>();
        processor.CustomReservationValidityOverride = TimeSpan.FromMilliseconds(100);

        var productId = Guid.NewGuid();
        await _client.PostAsJsonAsync("/api/diagnostics/reset-product", new ResetProductStockRequest(
            ProductId: productId,
            InitialStock: 2,
            Name: "Microlote Marco 3 — Expiração de Reserva e DLQ",
            Price: 72.00m
        ));

        try
        {
            var res = await _client.PostAsJsonAsync("/api/checkout/async", new CheckoutRequest(
                ProductId: productId,
                CustomerName: "Saul Santos",
                CustomerEmail: "expire_reservation@example.com.br",
                PaymentMethod: "Boleto",
                PaymentToken: "tok_boleto_pending"
            ));
            var accepted = await res.Content.ReadFromJsonAsync<CheckoutAcceptedResponse>();
            Assert.NotNull(accepted);

            // Aguardar reserva entrar em StockReserved ou já ser expirada pelo worker
            await Task.Delay(250);
            await expirationWorker.ExpireOverdueReservationsAsync(DateTimeOffset.UtcNow.AddSeconds(1));

            // Rodar uma 2ª vez para provar que a compensação é condicional ao estado da reserva e NÃO devolve estoque duplicado (RF04)!
            var secondRunCompensated = await expirationWorker.ExpireOverdueReservationsAsync(DateTimeOffset.UtcNow.AddSeconds(1));
            Assert.Equal(0, secondRunCompensated);

            var expiredOrder = await _client.GetFromJsonAsync<OrderStatusResponse>($"/api/orders/{accepted.OrderId}");
            Assert.NotNull(expiredOrder);
            Assert.Equal("ReservationReleased", expiredOrder.Status);

            // Modo 6: Webhook atrasado (fora de ordem) chegando DEPOIS que a reserva já expirou -> descartado sem efeito (RN05 / RF03)
            var lateWebhookPayload = new PaymentWebhookRequest(
                NotificationId: Guid.NewGuid(),
                OrderId: accepted.OrderId,
                TransactionId: "tx_late_after_expiry",
                PaymentMethod: "Boleto",
                Amount: 72.00m,
                Approved: true,
                FailureReason: null,
                AggregateVersion: 2
            );
            var lateJson = JsonSerializer.Serialize(lateWebhookPayload);
            var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var sig = WebhookSignatureValidator.ComputeSignature(WebhookSignatureValidator.DefaultSecretKey, ts, lateJson);

            using var lateReq = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/payment")
            {
                Content = new StringContent(lateJson, Encoding.UTF8, "application/json")
            };
            lateReq.Headers.Add(WebhookSignatureValidator.TimestampHeaderName, ts.ToString());
            lateReq.Headers.Add(WebhookSignatureValidator.SignatureHeaderName, sig);

            var lateRes = await _client.SendAsync(lateReq);
            Assert.Equal(HttpStatusCode.OK, lateRes.StatusCode);
            var lateBody = await lateRes.Content.ReadFromJsonAsync<PaymentWebhookResponse>();
            Assert.NotNull(lateBody);
            Assert.Equal(nameof(WebhookNotificationOutcome.OutOfOrderOrStaleDiscarded), lateBody.Outcome);

            // Modo 7B: Mensagem venenosa encaminhada à Dead-Letter Queue com causa classificada (RNF11)
            var poisonEvt = new OrderSubmittedEvent(
                MessageId: Guid.NewGuid(),
                OrderId: Guid.NewGuid(),
                ProductId: productId,
                AggregateVersion: 1,
                TotalAmount: 72.00m,
                CustomerName: "Saul Santos",
                CustomerEmail: "poison_dlq@example.com.br",
                CorrelationId: "corr-dlq-test",
                SubmittedAt: DateTimeOffset.UtcNow
            );

            var dlqOutcome = await processor.ProcessOrderSubmittedAsync(poisonEvt);
            Assert.Equal(ReservationProcessingOutcome.DeadLettered, dlqOutcome);

            var orderRepo = _factory.Services.GetRequiredService<IOrderRepository>();
            var dlqMessages = await orderRepo.GetDeadLetterMessagesAsync();
            Assert.Contains(dlqMessages, m =>
                m.MessageId == poisonEvt.MessageId &&
                !string.IsNullOrWhiteSpace(m.FailureReason) &&
                !string.IsNullOrWhiteSpace(m.ExceptionType) &&
                m.RetryCount == StockReservationProcessor.MaxProcessingAttempts);

            // Critério Seção 11.2: Estoque integralmente recomposto (2 unidades), 0 reservas ativas e invariante RN01 preservada!
            var audit = await _client.GetFromJsonAsync<StockInvariantAuditResponse>($"/api/diagnostics/invariant/{productId}?initialStock=2");
            Assert.NotNull(audit);
            Assert.Equal(2, audit.CurrentStock);
            Assert.Equal(0, audit.ActiveStockReservedOrders);
            Assert.Equal(1, audit.ReservationReleasedOrders);
            Assert.True(audit.DeadLetterMessagesCount >= 1);
            Assert.True(audit.InvariantRN01Valid);
        }
        finally
        {
            processor.CustomReservationValidityOverride = null;
        }
    }

    private async Task<OrderStatusResponse> WaitForTerminalOrderAsync(Guid orderId)
    {
        OrderStatusResponse? status = null;
        for (int i = 0; i < 40; i++)
        {
            status = await _client.GetFromJsonAsync<OrderStatusResponse>($"/api/orders/{orderId}");
            if (status is { IsTerminal: true })
                return status;
            await Task.Delay(50);
        }
        return status!;
    }

    private async Task<OrderStatusResponse> WaitForOrderStatusAsync(Guid orderId, string expectedStatus)
    {
        OrderStatusResponse? status = null;
        for (int i = 0; i < 40; i++)
        {
            status = await _client.GetFromJsonAsync<OrderStatusResponse>($"/api/orders/{orderId}");
            if (status is not null && string.Equals(status.Status, expectedStatus, StringComparison.OrdinalIgnoreCase))
                return status;
            await Task.Delay(50);
        }
        return status!;
    }
}
