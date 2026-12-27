namespace FeralBool.BlazorQuery;

internal sealed partial class QueryClient
{
    private abstract class QueryEntry(QueryTarget key)
    {
        internal QueryTarget Key { get; } = key;
        internal long Revision;
        internal long? UnusedSince;
        internal bool Invalidated;
        internal bool Dormant = true;
        internal abstract bool HasObservers { get; }
        internal abstract bool IsFetching { get; }
        internal abstract void CollectNotifications(List<Action> callbacks);
        internal abstract Task? RefreshAsync(QueryClient client, List<Action> callbacks);
        internal abstract void Reset(List<Action> callbacks, bool disposing);
    }

    private sealed class QueryEntry<T>(QueryKey<T> key) : QueryEntry(key)
    {
        internal T? Data;
        internal DateTimeOffset? UpdatedAt;
        private long _updatedTimestamp;
        internal Exception? Error;
        internal long SettledRevision;
        internal InFlightFetch<T>? CurrentFetch;
        internal List<QueryObserver<T>>? Observers;
        internal override bool HasObservers => Observers is { Count: > 0 };
        internal override bool IsFetching => CurrentFetch != null;

        internal QueryObserver<T>? GetCurrentObserver(long session)
        {
            if (Observers != null)
            {
                foreach (var observer in Observers)
                {
                    if (observer.Session == session)
                    {
                        return observer;
                    }
                }
            }

            return null;
        }

        internal bool IsFresh(TimeProvider clock, TimeSpan staleTime) =>
            staleTime > TimeSpan.Zero && UpdatedAt.HasValue && !Invalidated && Error is null &&
            clock.GetElapsedTime(_updatedTimestamp) < staleTime;

        internal void Store(T value, TimeProvider clock)
        {
            Data = value;
            UpdatedAt = clock.GetUtcNow();
            _updatedTimestamp = clock.GetTimestamp();
            Error = null;
            Invalidated = Dormant = false;
        }

        internal override void CollectNotifications(List<Action> callbacks)
        {
            if (Observers is null)
            {
                return;
            }

            foreach (var observer in Observers)
            {
                callbacks.Add(observer.Notify);
            }
        }

        internal override Task? RefreshAsync(QueryClient client, List<Action> callbacks)
        {
            var observer = GetCurrentObserver(client._session);
            if (CurrentFetch is { } currentFetch)
            {
                currentFetch.Invalidated = true;
                if (observer is null)
                {
                    return null;
                }

                currentFetch.FollowUpCompletion ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
                return currentFetch.FollowUpCompletion.Task;
            }

            return observer is null ? null : client.StartFetch(this, observer.QueryFn, callbacks).Refresh;
        }

        internal void Stop(List<Action> callbacks, T? replacement = default, bool clear = false)
        {
            if (CurrentFetch is not { } currentFetch)
            {
                return;
            }

            CurrentFetch = null;
            currentFetch.QueryFn = null;
            callbacks.Add(currentFetch.Cancel);
            if (clear)
            {
                currentFetch.Clear();
            }
            else
            {
                currentFetch.Complete(replacement);
                currentFetch.FollowUpCompletion?.TrySetResult(default!);
            }
        }

        internal override void Reset(List<Action> callbacks, bool disposing)
        {
            Stop(callbacks, clear: true);
            Data = default;
            UpdatedAt = null;
            Error = null;
            Dormant = true;
            Invalidated = false;
            if (disposing && Observers != null)
            {
                foreach (var observer in Observers)
                {
                    observer.Release();
                }

                Observers.Clear();
            }
        }
    }
}
