namespace FeralBool.BlazorQuery;

internal sealed partial class QueryClient
{
    private readonly Dictionary<long, PendingResultWrite> _pendingResultWrites = [];
    private long _writeOrder;

    internal CancellationTokenSource BeginWrite(bool hasResultKey, out long session, out long order,
        CancellationToken caller)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            session = _session;
            order = ++_writeOrder;
            _sessionWrites ??= new();
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_sessionWrites.Token, caller);
            if (hasResultKey)
            {
                _pendingResultWrites.Add(order, new());
            }
            return cancellation;
        }
    }

    internal void SelectWriteKey(QueryTarget? key, long order, long session, CancellationToken token)
    {
        lock (_gate)
        {
            CheckWriteUnderLock(session, token);
            if (key != null)
            {
                var pending = _pendingResultWrites[order];
                pending.Key = key;
                if (pending.NewerTargets is { } targets && IsTargeted(targets, key))
                {
                    _pendingResultWrites.Remove(order);
                }
                pending.NewerTargets = null;
            }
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
            if (key != null && _pendingResultWrites.Remove(order))
            {
                StoreData(key, value, callbacks);
                SupersedeOlderResults(key, order);
            }

            foreach (var target in targets)
            {
                SupersedeOlderResults(target, order);
            }
            refresh = MarkTargetsStaleAsync(targets, key, callbacks);
        }
        try
        {
            DispatchCallbacks(callbacks);
        }
        catch (AggregateException failure)
        {
            return Task.WhenAll(Task.FromException(failure), refresh);
        }
        return refresh;
    }

    private void SupersedeOlderResults(QueryTarget target, long order)
    {
        foreach (var (older, pending) in _pendingResultWrites)
        {
            if (older >= order)
            {
                continue;
            }
            if (pending.Key == null)
            {
                (pending.NewerTargets ??= []).Add(target);
            }
            else if (Matches(target, pending.Key))
            {
                _pendingResultWrites.Remove(older);
            }
        }
    }

    private static bool Matches(QueryTarget target, QueryTarget key) =>
        target == key || target is QueryGroup && target.Name == key.Name;

    internal static bool IsTargeted(IEnumerable<QueryTarget> targets, QueryTarget key)
    {
        foreach (var target in targets)
        {
            if (Matches(target, key))
            {
                return true;
            }
        }
        return false;
    }

    internal void EndResultWrite(long order)
    {
        lock (_gate)
        {
            _pendingResultWrites.Remove(order);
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

    private sealed class PendingResultWrite
    {
        internal QueryTarget? Key;
        internal HashSet<QueryTarget>? NewerTargets;
    }
}
