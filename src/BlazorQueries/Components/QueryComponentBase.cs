using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace BlazorQueries;

/// <summary>Base for Razor components that read queries in their own markup.</summary>
public abstract class QueryComponentBase : RenderBoundary, IDisposable
{
    private readonly Queue<RenderFrame> _pendingFrames = new();
    private RenderFrame? _renderingFrame;
    private RenderFrame? _latestFrame;
    private RenderFrame? _activeFrame;
    private QueryClient _client = null!;
    private IQueryTrace? _trace;
    private int _componentId;
    private bool _renderQueued;
    private bool _disposed;

    /// <summary>Initializes a query component before Blazor injects its scoped services.</summary>
    [DynamicDependency(nameof(Services), typeof(QueryComponentBase))]
    protected QueryComponentBase()
    {
    }

    [Inject]
    private IServiceProvider Services
    {
        set
        {
            _client = value.GetService<IQueryClient>() as QueryClient
                ?? throw new InvalidOperationException(
                    "QueryComponentBase requires the built-in IQueryClient. Call AddBlazorQueries() and remove any replacement IQueryClient registration.");
            _trace = value.GetService<IQueryTrace>();
        }
    }

    /// <summary>The scoped client shared with the application's other components and services.</summary>
    protected IQueryClient QueryClient => _client;

    /// <summary>Creates a reusable handle for a write with no response body. Keep one handle per action.</summary>
    protected MutationResult<TInput> UseMutation<TInput>(Func<TInput, CancellationToken, Task> execute,
        Action<MutationOptions<TInput>>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        return new(_client, execute, MutationOptions<TInput>.Configure(configure));
    }

    /// <summary>Creates a reusable handle for a write that returns a value. Keep one handle per action.</summary>
    protected MutationResult<TInput, TResult> UseMutation<TInput, TResult>(
        Func<TInput, CancellationToken, Task<TResult>> execute, Action<MutationOptions<TInput>>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        return new(_client, execute, MutationOptions<TInput>.Configure(configure));
    }

    /// <summary>Creates a reusable write handle that stores the service response at a key selected from the submitted input.</summary>
    protected MutationResult<TInput, TResult> UseMutationWithCacheUpdate<TInput, TResult>(
        Func<TInput, CancellationToken, Task<TResult>> execute, Func<TInput, QueryKey<TResult>> resultKey,
        Action<MutationOptions<TInput>>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(resultKey);
        return new(_client, execute, MutationOptions<TInput>.Configure(configure), resultKey);
    }

    /// <summary>Razor overrides this slot inside the render boundary.</summary>
    protected new virtual void BuildRenderTree(RenderTreeBuilder builder)
    {
    }

    private protected sealed override void RenderPage(RenderTreeBuilder builder)
    {
        if (_trace != null && _componentId == 0)
        {
            _componentId = _trace.NextComponent();
        }

        var frame = new RenderFrame();
        _renderingFrame = frame;
        try
        {
            BuildRenderTree(builder);
        }
        finally
        {
            _renderingFrame = null;
        }

        // A failed render has no matching after-render callback.
        _latestFrame = frame;
        _pendingFrames.Enqueue(frame);
        _trace?.Rendered(_componentId, frame.Keys, _pendingFrames.Count);
    }

    /// <summary>Read a query, binding the key's immutable argument to every fetch attempt.</summary>
    protected QueryResult<T> UseQuery<TArg, T>(QueryKey<TArg, T> key,
        Func<TArg, CancellationToken, Task<T>> fetch, QueryOptions? options = null) where TArg : notnull
    {
        ArgumentNullException.ThrowIfNull(fetch);
        return UseQuery(key, ct => fetch(key.Argument, ct), options);
    }

    /// <summary>Read the current snapshot. Only reads in the component's markup establish interest.</summary>
    protected QueryResult<T> UseQuery<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
        QueryOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(fetch);
        return UseQueryCore(key, fetch, options?.StaleTime ?? _client.DefaultStaleTime,
            options?.KeepPreviousData == true);
    }

    /// <summary>Read a reusable query during rendering with the definition's freshness window or the client default.</summary>
    protected QueryResult<T> UseQuery<T>(QueryOptions<T> query) => UseQuery(query, null);

    /// <summary>Read a reusable query during rendering with optional display settings and a freshness override.</summary>
    protected QueryResult<T> UseQuery<T>(QueryOptions<T> query, QueryOptions? options)
    {
        ArgumentNullException.ThrowIfNull(query);
        return UseQueryCore(query.Key, query.Fetch, options?.StaleTime ?? query.StaleTime ?? _client.DefaultStaleTime,
            options?.KeepPreviousData == true);
    }

    private QueryResult<T> UseQueryCore<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
        TimeSpan staleTime, bool keepPreviousData)
    {
        if (_renderingFrame?.GetValueOrDefault(key) is QuerySelection<T> repeated)
        {
            if (repeated.StaleTime != staleTime || repeated.KeepPreviousData != keepPreviousData)
            {
                throw new InvalidOperationException($"Conflicting options for query '{key.Name}' in one render.");
            }

            return repeated.Result;
        }

        var snapshot = _client.GetSnapshot(key, staleTime);
        var previousSelection = _latestFrame?.GetValueOrDefault(key) as QuerySelection<T>;
        if (_renderingFrame is null)
        {
            return new(snapshot, false, null, previousSelection?.Session == snapshot.Session
                ? previousSelection.Binding.CreateRefetchCallback(snapshot.Session) : NoRetryAsync);
        }

        var binding = previousSelection?.Binding ?? new QueryBinding<T>(snapshot);
        var shouldFetchOnAttach = !binding.IsAttached && snapshot.IsStale && snapshot.Session == binding.Initial.Session;
        var placeholderSelection = keepPreviousData &&
            _latestFrame?.Pager is QuerySelection<T> page &&
            page.Session == snapshot.Session &&
            page.SourceKey.Name == key.Name && page.SourceKey.GetType() == key.GetType() && page.SourceKey != key
            ? page : null;

        var result = new QueryResult<T>(snapshot, shouldFetchOnAttach, placeholderSelection?.Result,
            binding.CreateRefetchCallback(snapshot.Session));
        var placeholderSourceKey = result.IsPlaceholderData ? placeholderSelection!.SourceKey : key;
        var selection = new QuerySelection<T>(key, binding, fetch, snapshot.Session, staleTime,
            keepPreviousData, result, placeholderSourceKey);
        _renderingFrame.Add(key, selection);
        if (keepPreviousData)
        {
            _renderingFrame.RecordPager(selection);
        }

        return result;
    }

    private static Task NoRetryAsync() => Task.CompletedTask;

    /// <summary>Reconcile one completed interactive render. Overrides must call the base implementation.</summary>
    protected override void OnAfterRender(bool firstRender)
    {
        if (_disposed)
        {
            return;
        }

        var frame = _pendingFrames.Dequeue();
        _trace?.Acknowledged(_componentId, frame.Keys);
        var previous = _activeFrame;
        _activeFrame = frame;
        DetachUnusedSelections(previous, frame);
        foreach (var (key, selection) in frame)
        {
            // A later render may already have removed or replaced this selection.
            if (_disposed || _activeFrame != frame)
            {
                break;
            }

            if (_latestFrame?.GetValueOrDefault(key) is not { } currentSelection ||
                !selection.SharesBinding(currentSelection))
            {
                continue;
            }

            if (!selection.IsAttached)
            {
                _trace?.Attach(_componentId, key);
            }

            currentSelection.Connect(_client, QueueRender);
            if (!selection.SharesBinding(_activeFrame?.GetValueOrDefault(key)) && selection.IsAttached)
            {
                Detach(key, selection);
            }
        }
    }

    private void DetachUnusedSelections(RenderFrame? previous, RenderFrame? next)
    {
        if (previous is null)
        {
            return;
        }

        List<Exception>? errors = null;
        foreach (var (key, selection) in previous)
        {
            if (!selection.IsAttached || selection.SharesBinding(next?.GetValueOrDefault(key)))
            {
                continue;
            }

            try
            {
                Detach(key, selection);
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

    private void Detach(QueryTarget key, IQuerySelection selection)
    {
        try
        {
            selection.Detach();
        }
        finally
        {
            _trace?.Detach(_componentId, key);
        }
    }

    private void QueueRender()
    {
        if (_disposed)
        {
            return;
        }

        _ = InvokeAsync(async () =>
        {
            if (_disposed || _renderQueued)
            {
                return;
            }

            _renderQueued = true;
            await Task.Yield();
            _renderQueued = false;
            if (!_disposed)
            {
                StateHasChanged();
            }
        });
    }

    /// <summary>Release all subscriptions. Async disposal implementations must also call this method.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the component's subscriptions. Overrides must call the base implementation.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
        {
            return;
        }

        _pendingFrames.Clear();
        _latestFrame = null;
        var previous = _activeFrame;
        _activeFrame = null;
        try
        {
            DetachUnusedSelections(previous, null);
        }
        finally
        {
            _trace?.Disposed(_componentId);
        }
    }

    private sealed class RenderFrame : Dictionary<QueryTarget, IQuerySelection>
    {
        private int _pagerCount;
        internal IQuerySelection? Pager { get; private set; }
        internal void RecordPager(IQuerySelection selection) => Pager = ++_pagerCount == 1 ? selection : null;
    }

    private interface IQuerySelection
    {
        bool IsAttached { get; }
        bool SharesBinding(IQuerySelection? other);
        void Connect(QueryClient client, Action notify);
        void Detach();
    }

    private sealed class QuerySelection<T>(QueryKey<T> key, QueryBinding<T> binding,
        Func<CancellationToken, Task<T>> fetch,
        long session, TimeSpan staleTime, bool keepPreviousData,
        QueryResult<T> result, QueryKey<T> placeholderSourceKey) : IQuerySelection
    {
        internal QueryKey<T> SourceKey => placeholderSourceKey;
        internal QueryBinding<T> Binding => binding;
        internal TimeSpan StaleTime => staleTime;
        internal bool KeepPreviousData => keepPreviousData;
        internal long Session => session;
        internal QueryResult<T> Result => result;
        public bool IsAttached => binding.IsAttached;
        public bool SharesBinding(IQuerySelection? other) =>
            other is QuerySelection<T> selection && selection.Binding == binding;

        public void Connect(QueryClient client, Action notify)
        {
            if (binding.Observer is { } observer)
            {
                observer.Update(fetch, session);
            }
            else
            {
                client.Observe(key, fetch, notify, binding.Initial, out binding.Observer, staleTime);
                binding.Initial = default;
            }
        }

        public void Detach()
        {
            var observer = binding.Observer;
            binding.Observer = null;
            observer?.Dispose();
        }
    }

    private sealed class QueryBinding<T>(QuerySnapshot<T> initial)
    {
        internal QuerySnapshot<T> Initial = initial;
        internal QueryClient.QueryObserver<T>? Observer;
        internal bool IsAttached => Observer != null;
        internal Func<Task> CreateRefetchCallback(long session) => () =>
            Observer is { } observer && observer.Session == session
                ? observer.RefetchAsync(session) : Task.CompletedTask;
    }
}
