namespace BlazorQueries;

internal sealed partial class QueryClient
{
    private ITimer? _expiryTimer;
    private bool _expiryScheduled;

    private void ApplyRetentionIfUnused(QueryEntry entry)
    {
        if (entry.HasObservers || entry.IsFetching)
        {
            return;
        }

        if (settings.GcTime == TimeSpan.Zero)
        {
            _entries.Remove(entry.Key);
            return;
        }

        entry.UnusedSince = clock.GetTimestamp();
        if (!_expiryScheduled)
        {
            ScheduleExpiry(settings.GcTime);
        }
    }

    private void ScheduleExpiry(TimeSpan remaining)
    {
        var delay = TimeSpan.FromMilliseconds(Math.Clamp(Math.Ceiling(remaining.TotalMilliseconds), 1, int.MaxValue));
        _expiryScheduled = true;
        if (_expiryTimer is null)
        {
            using var flow = ExecutionContext.SuppressFlow();
            _expiryTimer = clock.CreateTimer(static state => ((QueryClient)state!).EvictExpiredEntries(),
                this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
        _expiryTimer.Change(delay, Timeout.InfiniteTimeSpan);
    }

    private void EvictExpiredEntries()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _expiryScheduled = false;
            long now = clock.GetTimestamp();
            TimeSpan? next = null;
            foreach (var entry in _entries.Values)
            {
                if (entry.UnusedSince is not { } since)
                {
                    continue;
                }

                var remaining = settings.GcTime - clock.GetElapsedTime(since, now);
                if (remaining <= TimeSpan.Zero)
                {
                    _entries.Remove(entry.Key);
                }
                else if (next is null || remaining < next)
                {
                    next = remaining;
                }
            }
            if (next is { } delay)
            {
                ScheduleExpiry(delay);
            }
        }
    }
}
