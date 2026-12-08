namespace Store.API.Endpoints;

using System.Text;
using System.Text.Json;
using Store.API.DTOs;
using Store.API.Security;
using Store.Domain.Repositories;

public static class WebhookEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public static void MapWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/webhooks")
                       .WithTags("Webhooks (Fatia 4 — Marco 3: Notificação Assíncrona Autenticada)");

        group.MapPost("/payment", async (
            HttpContext httpContext,
            IConfiguration configuration,
            IOrderRepository orderRepository,
            ILogger<Program> logger,
            CancellationToken ct) =>
        {
            using var reader = new StreamReader(httpContext.Request.Body, Encoding.UTF8);
            var rawBody = await reader.ReadToEndAsync(ct);

            var secretKey = configuration["Webhook:SecretKey"] ?? WebhookSignatureValidator.DefaultSecretKey;
            var signatureHeader = httpContext.Request.Headers[WebhookSignatureValidator.SignatureHeaderName].FirstOrDefault();
            var timestampHeader = httpContext.Request.Headers[WebhookSignatureValidator.TimestampHeaderName].FirstOrDefault();

            var (isValid, errorCode, errorMessage) = WebhookSignatureValidator.Validate(
                signatureHeader,
                timestampHeader,
                rawBody,
                secretKey);

            if (!isValid)
            {
                logger.LogWarning(
                    "Webhook de pagamento rejeitado por falha de autenticação/anti-replay ({ErrorCode}): {ErrorMessage}",
                    errorCode, errorMessage);

                return Results.Json(new
                {
                    code = errorCode,
                    message = errorMessage
                }, statusCode: StatusCodes.Status401Unauthorized);
            }

            PaymentWebhookRequest? payload;
            try
            {
                payload = JsonSerializer.Deserialize<PaymentWebhookRequest>(rawBody, JsonOptions);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { code = "INVALID_PAYLOAD", message = "Payload JSON inválido." });
            }

            if (payload is null || payload.OrderId == Guid.Empty)
            {
                return Results.BadRequest(new { code = "INVALID_PAYLOAD", message = "OrderId é obrigatório no webhook." });
            }

            var headerNotifId = httpContext.Request.Headers[WebhookSignatureValidator.NotificationIdHeaderName].FirstOrDefault();
            var notificationId = payload.NotificationId != Guid.Empty
                ? payload.NotificationId
                : (Guid.TryParse(headerNotifId, out var parsedId) ? parsedId : Guid.NewGuid());

            var outcome = await orderRepository.TryApplyPaymentWebhookAtomicAsync(
                notificationId: notificationId,
                orderId: payload.OrderId,
                approved: payload.Approved,
                transactionId: payload.TransactionId ?? string.Empty,
                failureReason: payload.FailureReason,
                eventAggregateVersion: payload.AggregateVersion,
                cancellationToken: ct);

            if (outcome == WebhookNotificationOutcome.OrderNotFound)
            {
                return Results.NotFound(new { code = "ORDER_NOT_FOUND", orderId = payload.OrderId });
            }

            logger.LogInformation(
                "Webhook {NotificationId} para pedido {OrderId} processado com desfecho {Outcome} (Approved={Approved}).",
                notificationId, payload.OrderId, outcome, payload.Approved);

            return Results.Ok(new PaymentWebhookResponse(
                NotificationId: notificationId,
                OrderId: payload.OrderId,
                Outcome: outcome.ToString(),
                ProcessedAt: DateTimeOffset.UtcNow
            ));
        })
        .WithName("ReceivePaymentWebhook")
        .WithSummary("Recebe notificação assíncrona do gateway autenticada por HMAC-SHA256 com proteção anti-replay e idempotência (RF03 / RNF15)");
    }
}
