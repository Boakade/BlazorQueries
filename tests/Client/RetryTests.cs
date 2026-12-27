namespace FeralBool.BlazorQuery.Client.Tests;

public class RetryTests
{
    private static readonly QueryKey<int, int> Key = new("profile", 42);

    [Fact]
    public async Task Retries_reuse_the_key_argument_and_exponential_delays_cap_at_30_seconds()
    {
        using var scope = new ClientScope(o => o.RetryCount = 7);
        var attempts = new List<int>();
        var read = scope.Client.FetchAsync(Key, (id, _) =>
        {
            attempts.Add(id);
            if (attempts.Count < 8)
            {
                throw new HttpRequestException();
            }

            return Task.FromResult(id);
        });
        foreach (int seconds in new[] { 1, 2, 4, 8, 16, 30, 30 })
        {
            int before = attempts.Count;
            scope.Clock.Advance(TimeSpan.FromSeconds(seconds) - TimeSpan.FromMilliseconds(1));
            Assert.Equal(before, attempts.Count);
            scope.Clock.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal(before + 1, attempts.Count);
        }

        Assert.Equal(42, await read.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(8, attempts.Count);
        Assert.All(attempts, id => Assert.Equal(42, id));
    }

    [Fact]
    public async Task Retry_uses_the_remaining_observer_after_the_first_leaves()
    {
        using var scope = new ClientScope(o => o.RetryCount = 1);
        var client = scope.Client;
        using var first = client.Observe(Key, _ => throw new HttpRequestException(), () => { }, client.GetSnapshot(Key));
        using var next = client.Observe(Key, _ => Task.FromResult(42), () => { }, client.GetSnapshot(Key));
        var retry = next.RefetchAsync(client.GetSnapshot(Key).Session);
        first.Dispose();
        scope.Clock.Advance(TimeSpan.FromSeconds(1));
        await retry.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(42, client.GetData(Key));
    }

    [Fact]
    public void A_previous_session_observer_does_not_keep_a_retry_alive()
    {
        using var scope = new ClientScope(o => o.RetryCount = 1);
        var client = scope.Client;
        using var previous = client.Observe(Key, _ => Task.FromResult(42), () => { }, client.GetSnapshot(Key));
        client.Clear();

        var current = client.Observe(Key, _ => throw new HttpRequestException(), () => { }, client.GetSnapshot(Key));
        Assert.True(client.GetSnapshot(Key).IsFetching);
        current.Dispose();
        scope.Clock.Advance(TimeSpan.FromSeconds(1));

        var snapshot = client.GetSnapshot(Key);
        Assert.Null(snapshot.Error);
        Assert.False(snapshot.IsFetching);
        Assert.False(snapshot.HasData);
    }

    [Fact]
    public async Task A_previous_session_observer_does_not_keep_a_canceled_waiter_alive()
    {
        using var scope = new ClientScope(o => o.RetryCount = 1);
        var client = scope.Client;
        using var previous = client.Observe(Key, _ => Task.FromResult(42), () => { }, client.GetSnapshot(Key));
        client.Clear();
        using var caller = new CancellationTokenSource();
        int attempts = 0;
        var read = client.FetchAsync(Key, _ =>
        {
            attempts++;
            throw new HttpRequestException();
        }, caller.Token);

        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        scope.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, attempts);
        Assert.False(client.GetSnapshot(Key).IsFetching);
        Assert.Null(client.GetSnapshot(Key).Error);
    }

    [Fact]
    public async Task An_imperative_waiter_can_finish_retries_after_the_component_leaves()
    {
        using var scope = new ClientScope(o => o.RetryCount = 1);
        var client = scope.Client;
        using var page = client.Observe(Key, _ => throw new HttpRequestException(), () => { }, client.GetSnapshot(Key));
        var retry = client.FetchAsync(Key, (id, _) => Task.FromResult(id));
        page.Dispose();
        scope.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(42, await retry.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task A_waiter_survives_navigation_and_another_callers_cancellation_during_backoff()
    {
        using var scope = new ClientScope(o => o.RetryCount = 1);
        var client = scope.Client;
        using var page = client.Observe(Key, _ => throw new HttpRequestException(), () => { }, client.GetSnapshot(Key));
        using var cancellation = new CancellationTokenSource();
        var survivor = client.FetchAsync(Key, (id, _) => Task.FromResult(id));
        var leaving = client.PrefetchAsync(Key, (_, _) => throw new InvalidOperationException(), cancellation.Token);
        page.Dispose();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        Assert.False(survivor.IsCompleted);
        scope.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(42, await survivor.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(42, client.GetData(Key));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retry_uses_a_surviving_caller_when_the_first_waiter_cancels(bool observe)
    {
        using var scope = new ClientScope(o => o.RetryCount = 1);
        var client = scope.Client;
        using var caller = new CancellationTokenSource();
        var leaving = client.PrefetchAsync(QueryOptions.Create(Key,
            (id, token) => Task.FromException<int>(new HttpRequestException())), cancellationToken: caller.Token);
        using var page = observe
            ? client.Observe(Key, _ => Task.FromResult(42), () => { }, client.GetSnapshot(Key))
            : null;
        var survivor = page?.RefetchAsync(client.GetSnapshot(Key).Session)
            ?? client.FetchAsync(Key, (id, _) => Task.FromResult(id));

        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        scope.Clock.Advance(TimeSpan.FromSeconds(1));
        await survivor.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(42, client.GetData(Key));
    }

    [Fact]
    public async Task Retry_uses_the_remaining_cancelable_waiter()
    {
        using var scope = new ClientScope(o => o.RetryCount = 1);
        var client = scope.Client;
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        var leaving = client.FetchAsync(Key, _ => throw new HttpRequestException(), first.Token);
        var survivor = client.FetchAsync(Key, (id, _) => Task.FromResult(id), second.Token);

        first.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        scope.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(42, await survivor.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_group_refresh_uses_the_remaining_caller_if_the_observer_leaves_before_dispatch(int retryCount)
    {
        using var scope = new ClientScope(options =>
        {
            options.StaleTime = TimeSpan.FromMinutes(1);
            options.RetryCount = retryCount;
        });
        var client = scope.Client;
        var first = new QueryKey<int, int>("profile", 41);
        client.SetData(first, 41);
        client.SetData(Key, 0);
        Task<int>? joined = null;
        var observerCalls = 0;
        using var leaving = client.Observe(Key, _ =>
        {
            observerCalls++;
            throw new ObjectDisposedException("page");
        }, () => { }, client.GetSnapshot(Key));
        using var trigger = client.Observe(first, _ =>
        {
            joined = client.FetchAsync(Key, (id, _) => Task.FromResult(id), CancellationToken.None);
            leaving.Dispose();
            return Task.FromResult(41);
        }, () => { }, client.GetSnapshot(first));

        var refresh = client.InvalidateAsync(new QueryGroup("profile"));
        scope.Clock.Advance(TimeSpan.FromSeconds(1));
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(joined);
        Assert.Equal(42, await joined);
        Assert.Equal(0, observerCalls);
    }

    [Fact]
    public async Task Cancellation_during_backoff_stops_retries()
    {
        using var scope = new ClientScope(o => o.RetryCount = 3);
        using var cts = new CancellationTokenSource();
        int calls = 0;
        var read = scope.Client.FetchAsync(Key, _ =>
        {
            calls++;
            throw new HttpRequestException();
        }, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        scope.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, calls);
        Assert.Null(scope.Client.GetSnapshot(Key).Error);
    }

    [Fact]
    public async Task A_service_timeout_is_a_failure_if_the_operation_is_not_canceled()
    {
        using var scope = new ClientScope(o => o.RetryCount = 1);
        int calls = 0;
        var timeout = new TaskCanceledException("timeout");
        var read = scope.Client.FetchAsync(Key, _ =>
        {
            calls++;
            throw timeout;
        });
        scope.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Same(timeout, await Assert.ThrowsAsync<TaskCanceledException>(() => read));
        Assert.True(read.IsFaulted);
        Assert.Equal(2, calls);
        Assert.Same(timeout, scope.Client.GetSnapshot(Key).Error);
    }
}
