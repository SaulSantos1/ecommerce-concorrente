namespace Store.Infrastructure.Resilience;

/// <summary>
/// Estados do Disjuntor (Circuit Breaker — RNF10).
/// </summary>
public enum CircuitBreakerState
{
    Closed = 0,
    Open = 1,
    HalfOpen = 2
}

/// <summary>
/// RNF10 / OE3: Disjuntor (Circuit Breaker) para chamadas ao gateway externo de pagamento,
/// com abertura por limiar de falhas consecutivas, reabertura gradual (Half-Open) e
/// contabilização de chamadas suprimidas durante a abertura do circuito (Seção 11.1).
/// </summary>
public sealed class PaymentGatewayCircuitBreaker
{
    private readonly object _sync = new();
    private int _consecutiveFailures;
    private DateTimeOffset _openedAt;
    private CircuitBreakerState _state = CircuitBreakerState.Closed;
    private long _suppressedCalls;
    private long _stateTransitions;

    public int FailureThreshold { get; set; } = 3;
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(10);

    public long SuppressedCallsCount => Interlocked.Read(ref _suppressedCalls);
    public long StateTransitionsCount => Interlocked.Read(ref _stateTransitions);

    public CircuitBreakerState CurrentState
    {
        get
        {
            lock (_sync)
            {
                EvaluateHalfOpenTransitionLocked(DateTimeOffset.UtcNow);
                return _state;
            }
        }
    }

    public int ConsecutiveFailures
    {
        get
        {
            lock (_sync)
            {
                return _consecutiveFailures;
            }
        }
    }

    /// <summary>
    /// Verifica se uma chamada ao gateway pode prosseguir.
    /// Se o disjuntor estiver aberto dentro da janela de bloqueio, incrementa a métrica de chamadas suprimidas e retorna false.
    /// </summary>
    public bool TryAllowRequest(DateTimeOffset? nowOverride = null)
    {
        var now = nowOverride ?? DateTimeOffset.UtcNow;
        lock (_sync)
        {
            EvaluateHalfOpenTransitionLocked(now);

            if (_state == CircuitBreakerState.Open)
            {
                Interlocked.Increment(ref _suppressedCalls);
                return false;
            }

            return true;
        }
    }

    public void RecordSuccess()
    {
        lock (_sync)
        {
            _consecutiveFailures = 0;
            if (_state != CircuitBreakerState.Closed)
            {
                _state = CircuitBreakerState.Closed;
                Interlocked.Increment(ref _stateTransitions);
            }
        }
    }

    public void RecordFailure(DateTimeOffset? nowOverride = null)
    {
        var now = nowOverride ?? DateTimeOffset.UtcNow;
        lock (_sync)
        {
            _consecutiveFailures++;

            if (_state == CircuitBreakerState.HalfOpen || _consecutiveFailures >= FailureThreshold)
            {
                if (_state != CircuitBreakerState.Open)
                {
                    Interlocked.Increment(ref _stateTransitions);
                }
                _state = CircuitBreakerState.Open;
                _openedAt = now;
            }
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _consecutiveFailures = 0;
            _state = CircuitBreakerState.Closed;
            _openedAt = default;
            Interlocked.Exchange(ref _suppressedCalls, 0);
            Interlocked.Exchange(ref _stateTransitions, 0);
        }
    }

    private void EvaluateHalfOpenTransitionLocked(DateTimeOffset now)
    {
        if (_state == CircuitBreakerState.Open && (now - _openedAt) >= BreakDuration)
        {
            _state = CircuitBreakerState.HalfOpen;
            Interlocked.Increment(ref _stateTransitions);
        }
    }
}
