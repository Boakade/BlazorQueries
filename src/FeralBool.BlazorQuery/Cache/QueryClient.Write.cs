namespace FeralBool.BlazorQuery;

internal sealed partial class QueryClient
{
    private readonly Dictionary<QueryTarget, PendingResultWrites> _pendingResultWrites = [];
    private long _writeOrder;

    internal long RegisterWrite(QueryTarget? key, long session, CancellationToken token)
    {
        lock (_gate)
        {
            CheckWriteUnderLock(session, token);
            if (key != null)
            {
                if (!_pendingResultWrites.TryGetValue(key, out var pending))
                {
                    pending = new();
                    _pendingResultWrites.Add(key, pending);
                }
                pending.Count++;
            }
            return ++_writeOrder;
        }
    }

    internal Task ApplyWriteAsync<T>(QueryKey<T>? key, T value, QueryTarget[] targets, long order,
        long session, CancellationToken token)
    {
        List<Action> callbacks = [];
        Task refresh;
        lock (_gate)
        {
            CheckWriteUnderLock(session, token);
            if (key != null)
            {
                var pending = _pendingResultWrites[key];
                if (order > pending.LastApplied)
                {
                    StoreData(key, value, callbacks);
                    pending.LastApplied = order;
                }
            }

            foreach (var (otherKey, writes) in _pendingResultWrites)
            {
                if (order > writes.LastApplied && IsTargeted(targets, otherKey))
                {
                    writes.LastApplied = order;
                }
            }
            refresh = MarkTargetsStaleAsync(targets, key, callbacks);
        }
        DispatchCallbacks(callbacks);
        return refresh;
    }

    internal static bool IsTargeted(QueryTarget[] targets, QueryTarget key)
    {
        foreach (var target in targets)
        {
            if (target == key || target is QueryGroup && target.Name == key.Name)
            {
                return true;
            }
        }
        return false;
    }

    internal void EndResultWrite(QueryTarget key, long session)
    {
        lock (_gate)
        {
            if (_session == session && --_pendingResultWrites[key].Count == 0)
            {
                _pendingResultWrites.Remove(key);
            }
        }
    }

    private void CheckWriteUnderLock(long session, CancellationToken token)
    {
        if (_session != session)
        {
            throw new OperationCanceledException();
        }

        token.ThrowIfCancellationRequested();
    }

    private sealed class PendingResultWrites
    {
        internal int Count;
        internal long LastApplied;
    }
}
