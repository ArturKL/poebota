using System.Globalization;
using System.Net;

namespace PoEBot.Trade.Http;

public sealed class TradeRateLimiter
{
    private readonly object _gate = new();
    private readonly Dictionary<string, ScopeState> _scopes = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;

    public TradeRateLimiter(TimeProvider time)
    {
        _time = time;
    }

    public async Task WaitAsync(string scope, CancellationToken cancellationToken)
    {
        while (true)
        {
            TimeSpan wait;
            lock (_gate)
            {
                var state = GetOrCreate(scope);
                var now = _time.GetUtcNow();
                Trim(state, now);
                wait = GetWait(state, now);
                if (wait <= TimeSpan.Zero)
                {
                    state.RequestTimes.Add(now);
                    return;
                }
            }

            await Task.Delay(wait, _time, cancellationToken);
        }
    }

    public void Observe(string scope, HttpResponseMessage response)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            var state = GetOrCreate(scope);
            ObserveRules(state, response.Headers, now);

            var retryAfter = GetRetryAfter(response.Headers, now);
            if (retryAfter is not null)
            {
                Block(state, retryAfter.Value);
            }
            else if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                Block(state, now.AddSeconds(60));
            }

            Trim(state, now);
        }
    }

    private ScopeState GetOrCreate(string scope)
    {
        if (!_scopes.TryGetValue(scope, out var state))
        {
            state = new ScopeState();
            _scopes.Add(scope, state);
        }

        return state;
    }

    private static TimeSpan GetWait(ScopeState state, DateTimeOffset now)
    {
        var wait = state.BlockedUntilUtc - now;
        foreach (var rule in state.Rules)
        {
            var cutoff = now - rule.Period;
            var count = 0;
            DateTimeOffset? oldest = null;
            foreach (var requestTime in state.RequestTimes)
            {
                if (requestTime <= cutoff)
                {
                    continue;
                }

                count++;
                oldest ??= requestTime;
            }

            if (count >= rule.MaxHits && oldest is not null)
            {
                var candidate = oldest.Value + rule.Period - now;
                if (candidate > wait)
                {
                    wait = candidate;
                }
            }
        }

        return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
    }

    private static void ObserveRules(ScopeState state, System.Net.Http.Headers.HttpResponseHeaders headers, DateTimeOffset now)
    {
        var parsedRules = new List<LimitRule>();
        foreach (var header in headers)
        {
            if (!header.Key.StartsWith("X-Rate-Limit-", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (header.Key.EndsWith("-State", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var value in header.Value)
                {
                    foreach (var triple in ParseTriples(value))
                    {
                        if (triple.Third > 0)
                        {
                            Block(state, now.AddSeconds(triple.Third));
                        }
                    }
                }

                continue;
            }

            if (string.Equals(header.Key, "X-Rate-Limit-Policy", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "X-Rate-Limit-Rules", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var value in header.Value)
            {
                parsedRules.AddRange(ParseTriples(value)
                    .Select(triple => new LimitRule(triple.First, TimeSpan.FromSeconds(triple.Second), TimeSpan.FromSeconds(triple.Third))));
            }
        }

        if (parsedRules.Count > 0)
        {
            state.Rules.Clear();
            state.Rules.AddRange(parsedRules);
        }
    }

    private void Trim(ScopeState state, DateTimeOffset now)
    {
        var maxPeriod = state.Rules.Count == 0
            ? TimeSpan.FromHours(24)
            : state.Rules.Max(rule => rule.Period);
        if (maxPeriod < TimeSpan.FromHours(24))
        {
            maxPeriod = TimeSpan.FromHours(24);
        }

        var cutoff = now - maxPeriod;
        state.RequestTimes.RemoveAll(time => time <= cutoff);
    }

    private static List<(int First, int Second, int Third)> ParseTriples(string value)
    {
        var result = new List<(int, int, int)>();
        foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = raw.Split(':');
            if (parts.Length != 3)
            {
                continue;
            }

            if (int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var first) &&
                int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var second) &&
                int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var third) &&
                first >= 0 && second > 0 && third >= 0)
            {
                result.Add((first, second, third));
            }
        }

        return result;
    }

    private static DateTimeOffset? GetRetryAfter(System.Net.Http.Headers.HttpResponseHeaders headers, DateTimeOffset now)
    {
        var retryAfter = headers.RetryAfter;
        if (retryAfter?.Delta is { } delta)
        {
            return now.Add(delta < TimeSpan.Zero ? TimeSpan.Zero : delta);
        }

        if (retryAfter?.Date is { } date)
        {
            return date > now ? date : now;
        }

        return null;
    }

    private static void Block(ScopeState state, DateTimeOffset until)
    {
        if (until > state.BlockedUntilUtc)
        {
            state.BlockedUntilUtc = until;
        }
    }

    private sealed class ScopeState
    {
        public List<DateTimeOffset> RequestTimes { get; } = [];
        public List<LimitRule> Rules { get; } = [];
        public DateTimeOffset BlockedUntilUtc { get; set; }
    }

    private sealed record LimitRule(int MaxHits, TimeSpan Period, TimeSpan RestrictFor);
}
