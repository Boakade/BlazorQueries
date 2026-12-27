using System.Diagnostics.CodeAnalysis;

namespace FeralBool.BlazorQuery.Client.Tests;

public sealed class QueryDefinitionTests
{
    private static readonly QueryKey<int, string> Key = new("profile", 42);
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Theory]
    [InlineData(false, 0, null, null, true)]
    [InlineData(false, 60, null, null, false)]
    [InlineData(false, 0, 60, null, false)]
    [InlineData(false, 60, 0, null, true)]
    [InlineData(false, 60, 60, 0, true)]
    [InlineData(false, 0, 0, 60, false)]
    [InlineData(true, 0, null, null, true)]
    [InlineData(true, 60, null, null, false)]
    [InlineData(true, 0, 60, null, false)]
    [InlineData(true, 60, 0, null, true)]
    [InlineData(true, 60, 60, 0, true)]
    [InlineData(true, 0, 0, 60, false)]
    public async Task Call_freshness_takes_precedence_over_definition_then_client(bool prefetch,
        int clientSeconds, int? definitionSeconds, int? callSeconds, bool refresh)
    {
        using var scope = new ClientScope(o => o.StaleTime = TimeSpan.FromSeconds(clientSeconds));
        IQueryClient client = scope.Client;
        client.SetData(Key, "cached");
        var calls = 0;
        Task<string> FetchAsync(int id, CancellationToken _)
        {
            Assert.Equal(42, id);
            calls++;
            return Task.FromResult("updated");
        }

        var query = definitionSeconds is { } seconds
            ? QueryOptions.Create(Key, FetchAsync, TimeSpan.FromSeconds(seconds))
            : QueryOptions.Create(Key, FetchAsync);
        var staleTime = callSeconds is { } value ? TimeSpan.FromSeconds(value) : (TimeSpan?)null;
        var expected = refresh ? "updated" : "cached";
        if (prefetch)
        {
            await client.PrefetchAsync(query, staleTime);
        }
        else
        {
            Assert.Equal(expected, await client.FetchAsync(query, staleTime));
        }

        Assert.Equal(expected, client.GetData(query.Key));
        Assert.Equal(refresh ? 1 : 0, calls);
    }

    [Fact]
    public async Task Each_imperative_call_uses_its_own_window_and_invalidation_ends_freshness()
    {
        using var scope = new ClientScope();
        IQueryClient client = scope.Client;
        var key = new QueryKey<string>("directory");
        var query = QueryOptions.Create(key, _ => Task.FromResult("updated"), Fresh);
        Assert.Same(key, query.Key);
        client.SetData(key, "cached");

        scope.Clock.Advance(Fresh);
        await client.PrefetchAsync(query, staleTime: Fresh + Fresh);
        Assert.Equal("cached", client.GetData(key));
        Assert.Equal("updated", await client.FetchAsync(query));

        var equal = QueryOptions.Create(new QueryKey<string>("directory"), _ => Task.FromResult("after invalidation"));
        Assert.Equal("updated", await client.FetchAsync(equal, staleTime: Fresh));
        await client.InvalidateAsync(key);
        await client.PrefetchAsync(equal, staleTime: Fresh);
        Assert.Equal("after invalidation", client.GetData(key));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_equal_key_joins_an_in_flight_refresh_even_when_caller_data_is_fresh(bool typedFirst)
    {
        using var scope = new ClientScope(o => o.StaleTime = typedFirst ? Fresh : TimeSpan.Zero);
        IQueryClient client = scope.Client;
        client.SetData(Key, "cached");

        var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var equal = new QueryKey<int, string>("profile", 42);
        var seed = QueryOptions.Create(Key, _ => response.Task, TimeSpan.Zero);
        var join = QueryOptions.Create(equal, _ => throw new InvalidOperationException(), Fresh);
        var first = typedFirst
            ? client.PrefetchAsync(seed)
            : client.PrefetchAsync(Key, _ => response.Task);
        var second = typedFirst
            ? client.FetchAsync(equal, _ => throw new InvalidOperationException())
            : client.FetchAsync(join);

        Assert.False(second.IsCompleted);
        response.SetResult("shared");
        await first.WaitAsync(Timeout);
        Assert.Equal("shared", await second.WaitAsync(Timeout));
    }

    [Fact]
    public async Task Canceling_a_typed_prefetch_leaves_other_waiters_running_and_service_errors_are_suppressed()
    {
        using var scope = new ClientScope();
        IQueryClient client = scope.Client;
        using var cancellation = new CancellationTokenSource();
        var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = CancellationToken.None;
        var query = QueryOptions.Create(Key, token =>
        {
            operation = token;
            return response.Task;
        }, Fresh);

        var canceled = client.PrefetchAsync(query, cancellationToken: cancellation.Token);
        var warm = client.PrefetchAsync(query, staleTime: TimeSpan.Zero);
        var read = client.FetchAsync(query);
        cancellation.Cancel();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.WaitAsync(Timeout));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.True(operation.CanBeCanceled);
        Assert.False(operation.IsCancellationRequested);

        var failure = new HttpRequestException();
        response.SetException(failure);
        await warm.WaitAsync(Timeout);
        Assert.Same(failure, await Assert.ThrowsAsync<HttpRequestException>(() => read.WaitAsync(Timeout)));
        Assert.False(client.TryGetData(Key, out _));
    }

    [Fact]
    public async Task A_pre_canceled_call_cannot_use_fresh_data()
    {
        using var scope = new ClientScope();
        IQueryClient client = scope.Client;
        client.SetData(Key, "cached");
        var query = QueryOptions.Create(Key, _ => throw new InvalidOperationException(), Fresh);
        var token = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.FetchAsync(query, cancellationToken: token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.PrefetchAsync(query, cancellationToken: token));
    }

    [Fact]
    public void Negative_freshness_is_rejected_at_each_entry_point()
    {
        using var scope = new ClientScope();
        IQueryClient client = scope.Client;
        var negative = TimeSpan.FromTicks(-1);
        var query = QueryOptions.Create(Key, (_, _) => Task.FromResult("unused"));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => QueryOptions.Create(Key, _ => Task.FromResult("unused"), negative));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => QueryOptions.Create(Key, (_, _) => Task.FromResult("unused"), negative));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => { _ = client.FetchAsync(query, staleTime: negative); });
        Assert.Throws<ArgumentOutOfRangeException>(
            () => { _ = client.PrefetchAsync(query, staleTime: negative); });
        Assert.False(client.TryGetData(Key, out _));
    }

    [Fact]
    public async Task Definitions_without_freshness_work_with_existing_client_implementations()
    {
        using var scope = new ClientScope();
        IQueryClient client = new ExistingClient(scope.Client);
        var query = QueryOptions.Create(Key, (_, _) => Task.FromResult("value"));
        var withFreshness = QueryOptions.Create(Key, (_, _) => Task.FromResult("unused"), Fresh);
        Assert.Equal("value", await client.FetchAsync(query));
        client.Clear();
        await client.PrefetchAsync(query);
        Assert.Equal("value", client.GetData(Key));

        Assert.Throws<NotSupportedException>(() => { _ = client.FetchAsync(query, staleTime: TimeSpan.Zero); });
        Assert.Throws<NotSupportedException>(() => { _ = client.PrefetchAsync(query, staleTime: TimeSpan.Zero); });
        Assert.Throws<NotSupportedException>(() => { _ = client.FetchAsync(withFreshness); });
        Assert.Throws<NotSupportedException>(() => { _ = client.PrefetchAsync(withFreshness); });
    }

    private sealed class ExistingClient(IQueryClient client) : IQueryClient
    {
        public Task<T> FetchAsync<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
            CancellationToken cancellationToken = default) => client.FetchAsync(key, fetch, cancellationToken);

        public Task<T> FetchAsync<TArg, T>(QueryKey<TArg, T> key, Func<TArg, CancellationToken, Task<T>> fetch,
            CancellationToken cancellationToken = default) where TArg : notnull =>
            client.FetchAsync(key, fetch, cancellationToken);

        public Task PrefetchAsync<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
            CancellationToken cancellationToken = default) => client.PrefetchAsync(key, fetch, cancellationToken);

        public Task PrefetchAsync<TArg, T>(QueryKey<TArg, T> key, Func<TArg, CancellationToken, Task<T>> fetch,
            CancellationToken cancellationToken = default) where TArg : notnull =>
            client.PrefetchAsync(key, fetch, cancellationToken);

        public T? GetData<T>(QueryKey<T> key) => client.GetData(key);

        public bool TryGetData<T>(QueryKey<T> key, [MaybeNullWhen(false)] out T value) =>
            client.TryGetData(key, out value);

        public void SetData<T>(QueryKey<T> key, T value) => client.SetData(key, value);

        public Task InvalidateAsync(QueryTarget target, CancellationToken cancellationToken = default) =>
            client.InvalidateAsync(target, cancellationToken);

        public void Clear() => client.Clear();
    }
}
