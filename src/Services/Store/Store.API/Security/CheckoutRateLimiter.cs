namespace Store.API.Security;

using System.Collections.Concurrent;

/// <summary>
/// RNF17: Limitação de taxa (Rate Limiting) por usuário (CustomerEmail) e por origem (IP / X-Forwarded-For)
/// no endereço de checkout.
/// </summary>
public sealed class CheckoutRateLimiter
{
    private readonly ConcurrentDictionary<string, CounterWindow> _userCounters = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CounterWindow> _originCounters = new(StringComparer.OrdinalIgnoreCase);
    private long _rejectedByRateLimit;

    public int DefaultMaxPerUserPerMinute { get; set; } = 5000;
    public int DefaultMaxPerOriginPerMinute { get; set; } = 10000;
    public TimeSpan WindowDuration { get; set; } = TimeSpan.FromMinutes(1);

    public long RejectedByRateLimitCount => Interlocked.Read(ref _rejectedByRateLimit);

    public (bool Allowed, string? LimitedDimension, int LimitUsed) TryAcquire(
        string customerEmail,
        string clientOriginIp,
        int? customMaxPerUser = null,
        int? customMaxPerOrigin = null)
    {
        var now = DateTimeOffset.UtcNow;
        var userLimit = customMaxPerUser ?? DefaultMaxPerUserPerMinute;
        var originLimit = customMaxPerOrigin ?? DefaultMaxPerOriginPerMinute;

        if (!string.IsNullOrWhiteSpace(customerEmail))
        {
            var userKey = customerEmail.Trim().ToLowerInvariant();
            var userCount = IncrementWindow(_userCounters, userKey, now);
            if (userCount > userLimit)
            {
                Interlocked.Increment(ref _rejectedByRateLimit);
                return (false, $"user:{userKey}", userLimit);
            }
        }

        if (!string.IsNullOrWhiteSpace(clientOriginIp))
        {
            var originKey = clientOriginIp.Trim();
            var originCount = IncrementWindow(_originCounters, originKey, now);
            if (originCount > originLimit)
            {
                Interlocked.Increment(ref _rejectedByRateLimit);
                return (false, $"origin:{originKey}", originLimit);
            }
        }

        return (true, null, 0);
    }

    public void Reset()
    {
        _userCounters.Clear();
        _originCounters.Clear();
        Interlocked.Exchange(ref _rejectedByRateLimit, 0);
    }

    private int IncrementWindow(ConcurrentDictionary<string, CounterWindow> dict, string key, DateTimeOffset now)
    {
        var window = dict.AddOrUpdate(
            key,
            _ => new CounterWindow(now, 1),
            (_, existing) =>
            {
                if ((now - existing.WindowStart) >= WindowDuration)
                {
                    return new CounterWindow(now, 1);
                }
                return existing with { Count = existing.Count + 1 };
            });

        return window.Count;
    }

    private readonly record struct CounterWindow(DateTimeOffset WindowStart, int Count);
}
