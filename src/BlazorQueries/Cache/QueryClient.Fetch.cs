namespace BlazorQueries;

internal sealed partial class QueryClient
{
    private sealed class FetchWaiter<T>(bool prefetch, Func<CancellationToken, Task<T>>? queryFn)
    {
        internal readonly TaskCompletionSource<T> Source = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Func<CancellationToken, Task<T>>? QueryFn = queryFn;
        internal CancellationTokenRegistration Registration;

        internal void Complete(T? value, Exception? error)
        {
            Registration.Unregister();
            if (error != null && !prefetch)
            {
                Source.TrySetException(error);
            }
            else
            {
                Source.TrySetResult(value!);
            }
        }
    }

    private sealed class InFlightFetch<T>(TaskCompletionSource<T>? completion) : IDisposable
    {
        private readonly CancellationTokenSource _cancellation = new();
        private TaskCompletionSource<T>? _results;
        private TaskCompletionSource<T>? _refresh = completion;

        internal Task<T> Result => (_results ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        internal Task<T> Refresh => (_refresh ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        internal CancellationToken Token => _cancellation.Token;
        internal QueryObserver<T>? InitialObserver;
        internal Func<CancellationToken, Task<T>>? WaiterQueryFn;
        internal Func<CancellationToken, Task<T>>? SharedQueryFn;
        internal HashSet<FetchWaiter<T>>? Cancelable;
        internal bool NeedsWaiterQueryFn = true;
        internal bool HasWaiters => HasSharedWaiter || Cancelable is { Count: > 0 };
        internal bool HasSharedWaiter;
        internal bool Invalidated;
        internal TaskCompletionSource<T>? FollowUpCompletion;

        internal void Complete(T? value, Exception? error = null)
        {
            if (error != null)
            {
                _results?.TrySetException(error);
            }
            else
            {
                _results?.TrySetResult(value!);
            }

            _refresh?.TrySetResult(value!);
            if (Cancelable != null)
            {
                foreach (var waiter in Cancelable)
                {
                    waiter.Complete(value, error);
                }
            }
            ReleaseWaiters();
        }

        internal void Clear()
        {
            _results?.TrySetCanceled();
            _refresh?.TrySetCanceled();
            FollowUpCompletion?.TrySetCanceled();
            if (Cancelable is not null)
            {
                foreach (var waiter in Cancelable)
                {
                    waiter.Registration.Unregister();
                    waiter.Source.TrySetCanceled();
                }
            }
            ReleaseWaiters();
        }

        private void ReleaseWaiters()
        {
            InitialObserver = null;
            WaiterQueryFn = null;
            SharedQueryFn = null;
            Cancelable = null;
        }

        internal void Cancel()
        {
            try
            {
                _cancellation.Cancel();
            }
            finally
            {
                Dispose();
            }
        }

        public void Dispose() => _cancellation.Dispose();
    }

    public Task<T> FetchAsync<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
        CancellationToken cancellationToken = default) =>
        FetchCoreAsync(key, fetch, settings.StaleTime, prefetch: false, cancellationToken);

    public Task<T> FetchAsync<TArg, T>(QueryKey<TArg, T> key, Func<TArg, CancellationToken, Task<T>> fetch,
        CancellationToken cancellationToken = default) where TArg : notnull
    {
        ArgumentNullException.ThrowIfNull(fetch);
        return FetchAsync(key, ct => fetch(key.Argument, ct), cancellationToken);
    }

    public Task PrefetchAsync<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
        CancellationToken cancellationToken = default) =>
        FetchCoreAsync(key, fetch, settings.StaleTime, prefetch: true, cancellationToken);

    public Task PrefetchAsync<TArg, T>(QueryKey<TArg, T> key, Func<TArg, CancellationToken, Task<T>> fetch,
        CancellationToken cancellationToken = default) where TArg : notnull
    {
        ArgumentNullException.ThrowIfNull(fetch);
        return PrefetchAsync(key, ct => fetch(key.Argument, ct), cancellationToken);
    }

    internal Task<T> FetchCoreAsync<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
        TimeSpan staleTime, bool prefetch, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(fetch);
        if (token.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(token);
        }

        QueryEntry<T> entry;
        InFlightFetch<T> currentFetch;
        FetchWaiter<T>? waiter = null;
        Task<T> result;
        List<Action>? callbacks = null;
        lock (_gate)
        {
            ThrowIfDisposed();
            entry = GetOrCreate(key);
            if (entry.CurrentFetch is { } inFlight)
            {
                currentFetch = inFlight;
            }
            else if (entry.IsFresh(clock, staleTime))
            {
                ApplyRetentionIfUnused(entry);
                return Task.FromResult(entry.Data!);
            }
            else
            {
                callbacks = [];
                currentFetch = StartFetch(entry, callbacks);
                RecordChange(entry, callbacks);
            }
            var waiterQueryFn = currentFetch.NeedsWaiterQueryFn ? fetch : null;
            currentFetch.WaiterQueryFn ??= waiterQueryFn;
            if (token.CanBeCanceled)
            {
                waiter = new(prefetch, waiterQueryFn);
                (currentFetch.Cancelable ??= []).Add(waiter);
                result = waiter.Source.Task;
            }
            else
            {
                currentFetch.HasSharedWaiter = true;
                currentFetch.SharedQueryFn ??= waiterQueryFn;
                result = prefetch ? currentFetch.Refresh : currentFetch.Result;
            }
        }

        if (waiter != null)
        {
            RegisterCancellation(entry, currentFetch, waiter, token);
        }

        if (callbacks != null)
        {
            DispatchCallbacks(callbacks);
        }

        return result;
    }

    private void RegisterCancellation<T>(QueryEntry<T> entry, InFlightFetch<T> currentFetch,
        FetchWaiter<T> waiter, CancellationToken token)
    {
        var registration = token.Register(() => CancelWait(entry, currentFetch, waiter, token));
        lock (_gate)
        {
            if (waiter.Source.Task.IsCompleted)
            {
                registration.Unregister();
            }
            else
            {
                waiter.Registration = registration;
            }
        }
    }

    private void CancelWait<T>(QueryEntry<T> entry, InFlightFetch<T> currentFetch,
        FetchWaiter<T> waiter, CancellationToken token)
    {
        List<Action> callbacks = [];
        lock (_gate)
        {
            if (entry.CurrentFetch != currentFetch || !currentFetch.Cancelable!.Remove(waiter))
            {
                return;
            }

            if (waiter.QueryFn is { } queryFn && ReferenceEquals(currentFetch.WaiterQueryFn, queryFn))
            {
                currentFetch.WaiterQueryFn = currentFetch.SharedQueryFn ??
                    currentFetch.Cancelable.FirstOrDefault()?.QueryFn;
            }

            if (!currentFetch.HasWaiters && entry.GetCurrentObserver(_session) is null)
            {
                entry.Stop(callbacks);
                RecordChange(entry, callbacks);
                ApplyRetentionIfUnused(entry);
            }
        }
        try
        {
            DispatchCallbacks(callbacks);
        }
        finally
        {
            waiter.Source.TrySetCanceled(token);
        }
    }

    private InFlightFetch<T> StartFetch<T>(QueryEntry<T> entry, List<Action> callbacks,
        QueryObserver<T>? observer = null, TaskCompletionSource<T>? completion = null)
    {
        entry.UnusedSince = null;
        entry.Dormant = false;
        var currentFetch = new InFlightFetch<T>(completion) { InitialObserver = observer };
        entry.CurrentFetch = currentFetch;
        var token = currentFetch.Token;
        callbacks.Add(() => _ = ExecuteFetchAsync(entry, currentFetch, token));
        return currentFetch;
    }

    private async Task ExecuteFetchAsync<T>(QueryEntry<T> entry, InFlightFetch<T> currentFetch, CancellationToken token)
    {
        for (int retry = 0; ; retry++)
        {
            T value;
            Task<T>? request = null;
            try
            {
                if (retry > 0)
                {
                    var seconds = Math.Min(30, 1 << Math.Min(retry - 1, 5));
                    await Task.Delay(TimeSpan.FromSeconds(seconds), clock, token);
                }
                request = InvokeQueryFunctionAsync(entry, currentFetch, retry == settings.RetryCount, token);
                value = await request.WaitAsync(token);
            }
            catch (Exception failure)
            {
                if (token.IsCancellationRequested)
                {
                    if (request != null)
                    {
                        ObserveCompletion(request);
                    }
                    return;
                }

                if (retry < settings.RetryCount)
                {
                    continue;
                }

                SettleFetch(entry, currentFetch, default, failure);
                return;
            }
            SettleFetch(entry, currentFetch, value, null);
            return;
        }
    }

    internal static void ObserveCompletion(Task request)
    {
        using var flow = ExecutionContext.SuppressFlow();
        _ = ObserveCompletionAsync(request);

        static async Task ObserveCompletionAsync(Task task) =>
            await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private Task<T> InvokeQueryFunctionAsync<T>(QueryEntry<T> entry, InFlightFetch<T> currentFetch,
        bool finalAttempt, CancellationToken token)
    {
        Func<CancellationToken, Task<T>> queryFn;
        lock (_gate)
        {
            if (entry.CurrentFetch != currentFetch)
            {
                throw new OperationCanceledException(token);
            }
            queryFn = (currentFetch.InitialObserver?.QueryFn ?? currentFetch.WaiterQueryFn ??
                entry.GetCurrentObserver(_session)?.QueryFn)!;
            currentFetch.InitialObserver = null;
            currentFetch.NeedsWaiterQueryFn = !finalAttempt;
            if (finalAttempt || !currentFetch.HasWaiters)
            {
                currentFetch.WaiterQueryFn = null;
                currentFetch.SharedQueryFn = null;
                if (currentFetch.Cancelable != null)
                {
                    foreach (var waiter in currentFetch.Cancelable)
                    {
                        waiter.QueryFn = null;
                    }
                }
            }
        }
        return queryFn(token);
    }

    private void SettleFetch<T>(QueryEntry<T> entry, InFlightFetch<T> currentFetch, T? value, Exception? error)
    {
        List<Action> callbacks = [];
        lock (_gate)
        {
            if (entry.CurrentFetch != currentFetch)
            {
                return;
            }

            entry.CurrentFetch = null;
            if (error is null)
            {
                entry.Store(value!, clock);
            }
            else
            {
                entry.Error = error;
            }

            entry.Invalidated = currentFetch.Invalidated;

            if (currentFetch.Invalidated && entry.GetCurrentObserver(_session) is { } observer)
            {
                StartFetch(entry, callbacks, observer, currentFetch.FollowUpCompletion);
            }
            else
            {
                currentFetch.FollowUpCompletion?.TrySetResult(default!);
            }

            RecordChange(entry, callbacks);
            entry.SettledRevision = entry.Revision;
            ApplyRetentionIfUnused(entry);
            currentFetch.Complete(value, error);
        }
        currentFetch.Dispose();
        DispatchCallbacks(callbacks);
    }
}
