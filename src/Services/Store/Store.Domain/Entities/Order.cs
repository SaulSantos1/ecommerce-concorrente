namespace Store.Domain.Entities;

using Store.Domain.Enums;
using Store.Domain.Exceptions;

/// <summary>
/// Entidade de Pedido contendo a Máquina de Estados explícita, versão do agregado (RN05),
/// validade de reserva de 15 minutos (RN02) e tokenização de meio de pagamento (RF03 / RNF16).
/// </summary>
public class Order
{
    public static readonly TimeSpan DefaultReservationValidity = TimeSpan.FromMinutes(15);

    public Guid Id { get; private set; }
    public Guid ProductId { get; private set; }
    public int Quantity { get; private set; }
    public decimal TotalAmount { get; private set; }
    public string CustomerName { get; private set; } = string.Empty;
    public string CustomerEmail { get; private set; } = string.Empty;
    public string PaymentMethod { get; private set; } = "Card";
    public string PaymentToken { get; private set; } = "tok_card_visa";
    public string? GatewayChargeId { get; private set; }
    public OrderStatus Status { get; private set; }
    public string? FailureReason { get; private set; }
    public int Version { get; private set; } = 1;
    public DateTimeOffset? ReservedAt { get; private set; }
    public DateTimeOffset? ReservationExpiresAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    // Construtor público para hidratação (ex.: Dapper / persistência)
    public Order() { }

    public static Order Create(
        Guid productId,
        decimal totalAmount,
        string customerName,
        string customerEmail,
        int quantity = 1,
        string? paymentMethod = "Card",
        string? paymentToken = null)
    {
        if (productId == Guid.Empty)
            throw new ArgumentException("O identificador do produto é obrigatório.", nameof(productId));

        // RN03: Cada pedido corresponde a uma unidade de um único produto
        if (quantity != 1)
            throw new ArgumentOutOfRangeException(nameof(quantity), "Cada pedido deve conter exatamente 1 unidade (RN03).");

        if (totalAmount < 0)
            throw new ArgumentOutOfRangeException(nameof(totalAmount), "O valor do pedido não pode ser negativo.");

        if (string.IsNullOrWhiteSpace(customerName))
            throw new ArgumentException("O nome do comprador é obrigatório.", nameof(customerName));

        if (string.IsNullOrWhiteSpace(customerEmail))
            throw new ArgumentException("O e-mail do comprador é obrigatório.", nameof(customerEmail));

        var normalizedMethod = PaymentMethodExtensions.NormalizeMethod(paymentMethod);
        var sanitizedToken = PaymentMethodExtensions.SanitizeToken(paymentToken, normalizedMethod);
        var now = DateTimeOffset.UtcNow;

        return new Order
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            Quantity = quantity,
            TotalAmount = totalAmount,
            CustomerName = customerName.Trim(),
            CustomerEmail = customerEmail.Trim(),
            PaymentMethod = normalizedMethod,
            PaymentToken = sanitizedToken,
            Status = OrderStatus.Created,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    /// <summary>
    /// RN05: Evento cuja versão de agregado seja inferior à vigente é descartado sem efeito.
    /// </summary>
    public bool IsEventVersionStale(int eventAggregateVersion)
    {
        return eventAggregateVersion < Version;
    }

    /// <summary>
    /// Transição: Created -> StockReserved
    /// RN02: A reserva tem validade de quinze minutos contados da sua confirmação (ou TTL customizado em testes).
    /// </summary>
    public void ReserveStock(TimeSpan? customValidity = null)
    {
        if (Status != OrderStatus.Created)
        {
            throw new InvalidOrderStateTransitionException(Id, Status, OrderStatus.StockReserved);
        }

        var now = DateTimeOffset.UtcNow;
        var validity = customValidity ?? DefaultReservationValidity;

        Status = OrderStatus.StockReserved;
        ReservedAt = now;
        ReservationExpiresAt = now.Add(validity);
        Version++;
        UpdatedAt = now;
    }

    public void SetGatewayChargeId(string chargeId)
    {
        if (!string.IsNullOrWhiteSpace(chargeId))
        {
            GatewayChargeId = chargeId.Trim();
            UpdatedAt = DateTimeOffset.UtcNow;
        }
    }

    /// <summary>
    /// Verifica se a reserva está vencida sem confirmação de pagamento (RN02 / RF04).
    /// </summary>
    public bool IsReservationExpired(DateTimeOffset? referenceTime = null)
    {
        if (Status != OrderStatus.StockReserved || ReservationExpiresAt is null)
            return false;

        var now = referenceTime ?? DateTimeOffset.UtcNow;
        return now >= ReservationExpiresAt.Value;
    }

    /// <summary>
    /// Transição: Created -> RejectedOutOfStock (Checkout assíncrono quando estoque já está esgotado na fila)
    /// </summary>
    public void RejectByOutOfStock(string? reason = null)
    {
        if (Status != OrderStatus.Created)
        {
            throw new InvalidOrderStateTransitionException(Id, Status, OrderStatus.RejectedOutOfStock);
        }

        Status = OrderStatus.RejectedOutOfStock;
        FailureReason = string.IsNullOrWhiteSpace(reason)
            ? "Estoque esgotado para este microlote no momento do processamento da reserva."
            : reason;
        Version++;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Transição: StockReserved -> PaymentApproved
    /// </summary>
    public void ApprovePayment(string? gatewayChargeId = null)
    {
        if (Status != OrderStatus.StockReserved)
        {
            throw new InvalidOrderStateTransitionException(Id, Status, OrderStatus.PaymentApproved);
        }

        if (!string.IsNullOrWhiteSpace(gatewayChargeId))
        {
            GatewayChargeId = gatewayChargeId.Trim();
        }

        Status = OrderStatus.PaymentApproved;
        Version++;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Transição: PaymentApproved -> Confirmed
    /// </summary>
    public void Confirm()
    {
        if (Status != OrderStatus.PaymentApproved)
        {
            throw new InvalidOrderStateTransitionException(Id, Status, OrderStatus.Confirmed);
        }

        Status = OrderStatus.Confirmed;
        Version++;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Transição: StockReserved -> PaymentFailed
    /// </summary>
    public void FailPayment(string reason)
    {
        if (Status != OrderStatus.StockReserved)
        {
            throw new InvalidOrderStateTransitionException(Id, Status, OrderStatus.PaymentFailed);
        }

        Status = OrderStatus.PaymentFailed;
        FailureReason = reason;
        Version++;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Transição: PaymentFailed -> ReservationReleased
    /// </summary>
    public void ReleaseReservation()
    {
        if (Status != OrderStatus.PaymentFailed)
        {
            throw new InvalidOrderStateTransitionException(Id, Status, OrderStatus.ReservationReleased);
        }

        Status = OrderStatus.ReservationReleased;
        Version++;
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}
