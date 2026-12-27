using System.Diagnostics.CodeAnalysis;

namespace FeralBool.BlazorQuery;

internal sealed partial class QueryClient(QuerySettings settings, TimeProvider clock) : IQueryClient, IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<QueryTarget, QueryEntry> _entries = [];
    private long _session;
    private CancellationTokenSource? _sessionWrites;
    private long _revision;
    private bool _disposed;

    public T? GetData<T>(QueryKey<T> key) => TryGetData(key, out var value) ? value : default;

    public bool TryGetData<T>(QueryKey<T> key, [MaybeNullWhen(false)] out T value)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_gate)
        {
            ThrowIfDisposed();
            if (Find(key) is { UpdatedAt: not null } entry)
            {
                value = entry.Data!;
                return true;
            }
            value = default;
            return false;
        }
    }

    public void SetData<T>(QueryKey<T> key, T value)
    {
        ArgumentNullException.ThrowIfNull(key);
        List<Action> callbacks = [];
        lock (_gate)
        {
            ThrowIfDisposed();
            StoreData(key, value, callbacks);
            if (_pendingResultWrites.TryGetValue(key, out var pending))
            {
                pending.LastApplied = ++_writeOrder;
            }
        }
        DispatchCallbacks(callbacks);
    }

    private void StoreData<T>(QueryKey<T> key, T value, List<Action> callbacks)
    {
        var entry = GetOrCreate(key);
        entry.Store(value, clock);
        entry.Stop(callbacks, value);
        RecordChange(entry, callbacks);
        entry.SettledRevision = entry.Revision;
        ApplyRetentionIfUnused(entry);
    }

    public Task InvalidateAsync(QueryTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        return InvalidateTargetsAsync([target], null).WaitAsync(cancellationToken);
    }

    internal Task InvalidateTargetsAsync(ReadOnlySpan<QueryTarget> targets, long? expectedSession)
    {
        if (targets.IsEmpty)
        {
            return Task.CompletedTask;
        }

        List<Action> callbacks = [];
        Task refresh;
        lock (_gate)
        {
            if (expectedSession.HasValue && _session != expectedSession)
            {
                return Task.CompletedTask;
            }

            ThrowIfDisposed();
            refresh = MarkTargetsStaleAsync(targets, null, callbacks);
        }
        DispatchCallbacks(callbacks);
        return refresh;
    }

    private Task MarkTargetsStaleAsync(ReadOnlySpan<QueryTarget> targets, QueryTarget? exclude, List<Action> callbacks)
    {
        List<Task> refreshes = [];
        foreach (var target in targets)
        {
            if (target is QueryGroup)
            {
                foreach (var entry in _entries.Values)
                {
                    if (entry.Key.Name == target.Name)
                    {
                        MarkStale(entry);
                    }
                }
            }
            else if (_entries.TryGetValue(target, out var entry))
            {
                MarkStale(entry);
            }
        }
        return Task.WhenAll(refreshes);

        void MarkStale(QueryEntry entry)
        {
            if (entry.Key == exclude || entry.Dormant)
            {
                return;
            }

            entry.Invalidated = true;
            if (entry.RefreshAsync(this, callbacks) is { } task)
            {
                refreshes.Add(task);
            }

            RecordChange(entry, callbacks);
        }
    }

    internal CancellationTokenSource BeginWrite(CancellationToken caller, out long originatingSession)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            originatingSession = _session;
            _sessionWrites ??= new();
            return CancellationTokenSource.CreateLinkedTokenSource(_sessionWrites.Token, caller);
        }
    }

    internal void CheckWrite(long expectedSession, CancellationToken token)
    {
        lock (_gate)
        {
            CheckWriteUnderLock(expectedSession, token);
        }
    }

    public void Clear() => Reset(disposing: false);

    public void Dispose() => Reset(disposing: true);

    private void Reset(bool disposing)
    {
        List<Action> callbacks = [];
        lock (_gate)
        {
            if (disposing && _disposed)
            {
                return;
            }

            ThrowIfDisposed();
            _disposed = disposing;
            _session++;
            _pendingResultWrites.Clear();
            if (_sessionWrites is { } writes)
            {
                _sessionWrites = null;
                callbacks.Add(() =>
                {
                    using (writes)
                    {
                        writes.Cancel();
                    }
                });
            }
            foreach (var entry in _entries.Values)
            {
                entry.Reset(callbacks, disposing);
                if (disposing || !entry.HasObservers)
                {
                    _entries.Remove(entry.Key);
                }
                else
                {
                    RecordChange(entry, callbacks);
                }
            }

            _expiryTimer?.Dispose();
            _expiryTimer = null;
            _expiryScheduled = false;
        }
        DispatchCallbacks(callbacks);
    }

    private QueryEntry<T>? Find<T>(QueryKey<T> key)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            return null;
        }

        if (entry.UnusedSince is { } since && clock.GetElapsedTime(since) >= settings.GcTime)
        {
            return null;
        }

        return (QueryEntry<T>)entry;
    }

    private QueryEntry<T> GetOrCreate<T>(QueryKey<T> key)
    {
        if (Find(key) is { } entry)
        {
            return entry;
        }

        var created = new QueryEntry<T>(key);
        _entries[key] = created;
        return created;
    }

    private void RecordChange(QueryEntry entry, List<Action> callbacks)
    {
        entry.Revision = ++_revision;
        entry.CollectNotifications(callbacks);
    }

    private static void DispatchCallbacks(List<Action> callbacks)
    {
        List<Exception>? errors = null;
        foreach (var callback in callbacks)
        {
            try
            {
                callback();
            }
            catch (Exception error)
            {
                (errors ??= []).Add(error);
            }
        }
        if (errors != null)
        {
            throw new AggregateException(errors).Flatten();
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
