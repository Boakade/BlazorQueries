namespace FeralBool.BlazorQuery;

internal sealed partial class QueryClient
{
    internal TimeSpan DefaultStaleTime => settings.StaleTime;

    internal QuerySnapshot<T> GetSnapshot<T>(QueryKey<T> key, TimeSpan? staleTime = null)
    {
        var freshness = staleTime ?? settings.StaleTime;
        ArgumentOutOfRangeException.ThrowIfLessThan(freshness, TimeSpan.Zero);
        lock (_gate)
        {
            ThrowIfDisposed();
            var entry = Find(key);
            if (entry is null)
            {
                return new(default, null, null, false, true, _session, 0);
            }

            return new(entry.Data, entry.UpdatedAt, entry.IsFetching ? null : entry.Error, entry.IsFetching,
                !entry.IsFresh(clock, freshness), _session, entry.Revision);
        }
    }

    internal QueryObserver<T> Observe<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> queryFn,
        Action changed, QuerySnapshot<T> rendered, TimeSpan? staleTime = null)
    {
        var freshness = staleTime ?? settings.StaleTime;
        ArgumentOutOfRangeException.ThrowIfLessThan(freshness, TimeSpan.Zero);
        List<Action> callbacks = [];
        var observer = new QueryObserver<T>(this, key, queryFn, changed, rendered.Session);
        lock (_gate)
        {
            ThrowIfDisposed();
            var entry = GetOrCreate(key);
            entry.UnusedSince = null;
            (entry.Observers ??= []).Add(observer);

            if (rendered.Session == _session && (entry.Invalidated || entry.SettledRevision <= rendered.Revision) &&
                !entry.IsFetching && !entry.IsFresh(clock, freshness))
            {
                StartFetch(entry, queryFn, callbacks);
                RecordChange(entry, callbacks);
            }
            else if (rendered.Session != _session || rendered.Revision != entry.Revision)
            {
                callbacks.Add(observer.Notify);
            }
        }
        DispatchCallbacks(callbacks);
        return observer;
    }

    internal sealed class QueryObserver<T>(QueryClient client, QueryKey<T> key,
        Func<CancellationToken, Task<T>> queryFn, Action changed, long session) : IDisposable
    {
        private Action? _notify = changed;
        internal long Session { get; private set; } = session;
        internal Func<CancellationToken, Task<T>> QueryFn { get; private set; } = queryFn;

        internal void Notify() => Volatile.Read(ref _notify)?.Invoke();

        internal void Update(Func<CancellationToken, Task<T>> queryFn, long? renderedSession = null)
        {
            lock (client._gate)
            {
                if (_notify is null || renderedSession.HasValue && renderedSession != client._session)
                {
                    return;
                }

                QueryFn = queryFn;
                Session = client._session;
            }
        }

        internal Task RefetchAsync(long session)
        {
            List<Action> callbacks = [];
            Task task;
            lock (client._gate)
            {
                if (_notify is null || client._session != session)
                {
                    return Task.CompletedTask;
                }

                var entry = client.GetOrCreate(key);
                if (entry.CurrentFetch != null)
                {
                    return entry.CurrentFetch.Refresh;
                }

                task = client.StartFetch(entry, QueryFn, callbacks).Refresh;
                client.RecordChange(entry, callbacks);
            }
            DispatchCallbacks(callbacks);
            return task;
        }

        internal void Release()
        {
            Volatile.Write(ref _notify, null);
            QueryFn = null!;
        }

        public void Dispose()
        {
            List<Action> callbacks = [];
            lock (client._gate)
            {
                if (_notify is null)
                {
                    return;
                }

                var entry = client.Find(key)!;
                entry.Observers!.Remove(this);
                Release();
                if (entry.GetCurrentObserver(client._session) is not null)
                {
                    return;
                }

                if (entry.CurrentFetch is { } currentFetch)
                {
                    currentFetch.FollowUpCompletion?.TrySetResult(default!);
                    currentFetch.FollowUpCompletion = null;
                    if (!currentFetch.HasWaiters)
                    {
                        entry.Stop(callbacks);
                        client.RecordChange(entry, callbacks);
                    }
                }
                client.ApplyRetentionIfUnused(entry);
            }
            DispatchCallbacks(callbacks);
        }
    }
}
