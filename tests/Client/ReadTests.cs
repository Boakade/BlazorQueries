using System.Globalization;

namespace FeralBool.BlazorQuery.Client.Tests;

public class ReadTests
{
    private static readonly QueryKey<int, string> Key = new("profile", 42);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task A_shared_failure_reaches_both_callers_and_a_new_read_can_recover()
    {
        using var scope = new ClientScope();
        IQueryClient client = scope.Client;
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = client.FetchAsync(Key, _ => pending.Task);
        var second = client.FetchAsync(new QueryKey<int, string>("profile", 42),
            (_, _) => Task.FromResult("duplicate"));
        var failure = new HttpRequestException("offline");
        pending.SetException(failure);

        Assert.Same(failure, await Assert.ThrowsAsync<HttpRequestException>(() => first.WaitAsync(Timeout)));
        Assert.Same(failure, await Assert.ThrowsAsync<HttpRequestException>(() => second.WaitAsync(Timeout)));
        Assert.False(client.TryGetData(Key, out _));
        Assert.Equal("Ada", await client.FetchAsync(Key, _ => Task.FromResult("Ada")));
        Assert.Equal("Ada", client.GetData(Key));
    }

    [Fact]
    public async Task A_new_reader_after_last_cancellation_does_not_join_abandoned_work()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        using var cts = new CancellationTokenSource();
        var held = new TaskCompletionSource<string>();
        var abandoned = client.FetchAsync(Key, _ => held.Task, cts.Token);
        cts.Cancel();
        var replacement = client.FetchAsync(Key, _ => Task.FromResult("new"));
        held.SetResult("old");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
        Assert.Equal("new", await replacement.WaitAsync(Timeout));
        Assert.Equal("new", client.GetData(Key));
    }

    [Fact]
    public async Task A_throwing_cancellation_callback_cannot_prevent_other_operations_from_stopping()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        var other = CancellationToken.None;
        var held = new TaskCompletionSource<string>();
        var first = client.FetchAsync(Key, token =>
        {
            token.Register(() => throw new InvalidOperationException("bad callback"));
            return held.Task;
        });
        var second = client.FetchAsync(new QueryKey<string>("other"), token =>
        {
            other = token;
            return held.Task;
        });
        Assert.Throws<AggregateException>(client.Clear);
        Assert.True(other.IsCancellationRequested);
        held.SetResult("late");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
    }

    [Fact]
    public async Task Concurrent_callers_share_the_first_fetch_and_one_canceled_wait_leaves_it_running()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        using var cancellation = new CancellationTokenSource();
        var response = new TaskCompletionSource<string>();
        var operation = CancellationToken.None;
        int calls = 0;
        var first = client.FetchAsync(Key, token =>
        {
            Interlocked.Increment(ref calls);
            operation = token;
            return response.Task;
        }, cancellation.Token);

        var tasks = new Task<string>[99];
        Parallel.For(0, tasks.Length, i =>
        {
            tasks[i] = client.FetchAsync(new QueryKey<int, string>("profile", 42), (_, _) =>
            {
                Interlocked.Increment(ref calls);
                return Task.FromResult("duplicate");
            });
        });
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Timeout));
        Assert.False(operation.IsCancellationRequested);
        response.SetResult("Ada");
        var results = await Task.WhenAll(tasks).WaitAsync(Timeout);
        Assert.All(results, value => Assert.Equal("Ada", value));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Prefetch_shares_the_operation_but_suppresses_only_service_errors()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        using var cts = new CancellationTokenSource();
        var response = new TaskCompletionSource<string>();
        var warm = client.PrefetchAsync(Key, (_, _) => response.Task);
        var cancelable = client.PrefetchAsync(Key, _ => throw new InvalidOperationException(), cts.Token);
        var read = client.FetchAsync(Key, _ => Task.FromResult("wrong"));
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelable.WaitAsync(Timeout));
        var error = new HttpRequestException();
        response.SetException(error);
        await warm.WaitAsync(Timeout);
        Assert.Same(error, await Assert.ThrowsAsync<HttpRequestException>(() => read));
        Assert.Same(error, client.GetSnapshot(Key).Error);
        Assert.Equal("recovered", await client.FetchAsync(Key, _ => Task.FromResult("recovered")));
        Assert.Null(client.GetSnapshot(Key).Error);
    }

    [Fact]
    public async Task Pre_canceled_calls_cannot_fetch_or_invalidate_even_a_fresh_entry()
    {
        using var scope = new ClientScope(o => o.StaleTime = TimeSpan.FromMinutes(1));
        IQueryClient client = scope.Client;
        var token = new CancellationToken(true);
        client.SetData(Key, "initial");
        int calls = 0;
        Task<string> FetchAsync(CancellationToken _) =>
            Task.FromResult((++calls).ToString(CultureInfo.InvariantCulture));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.FetchAsync(Key, FetchAsync, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.PrefetchAsync(Key, FetchAsync, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.InvalidateAsync(Key, token));
        Assert.Equal("initial", await client.FetchAsync(Key, FetchAsync));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Canceling_the_last_consumer_restores_the_settled_state_and_ignores_a_late_reply()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        client.SetData(Key, "old");
        var failure = new HttpRequestException();
        await client.PrefetchAsync(Key, _ => throw failure);
        using var cts = new CancellationTokenSource();
        var late = new TaskCompletionSource<string>();
        var operation = CancellationToken.None;
        var read = client.FetchAsync(Key, token =>
        {
            operation = token;
            return late.Task;
        }, cts.Token);
        Assert.Null(client.GetSnapshot(Key).Error);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Timeout));
        Assert.True(operation.IsCancellationRequested);
        var restored = client.GetSnapshot(Key);
        Assert.False(restored.IsFetching);
        Assert.Same(failure, restored.Error);
        Assert.Equal("old", restored.Data);
        Assert.Equal("new", await client.FetchAsync(Key, _ => Task.FromResult("new")));
        late.SetResult("obsolete");
        Assert.Equal("new", client.GetData(Key));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SetData_satisfies_waiters_before_the_service_replies(bool fail)
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        var late = new TaskCompletionSource<string>();
        var operation = CancellationToken.None;
        var read = client.FetchAsync(Key, token =>
        {
            operation = token;
            return late.Task;
        });
        var joined = client.FetchAsync(Key, _ => throw new InvalidOperationException());
        client.SetData(Key, "authoritative");
        Assert.True(operation.IsCancellationRequested);
        Assert.Equal("authoritative", await read.WaitAsync(Timeout));
        Assert.Equal("authoritative", await joined.WaitAsync(Timeout));
        if (fail)
        {
            late.SetException(new HttpRequestException());
        }
        else
        {
            late.SetResult("obsolete");
        }

        Assert.Equal("authoritative", client.GetData(Key));
        Assert.Null(client.GetSnapshot(Key).Error);
    }

    [Fact]
    public async Task Clear_cancels_local_waits_and_an_old_session_cannot_replace_the_next_one()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        var late = new TaskCompletionSource<string>();
        var first = client.FetchAsync(Key, _ => late.Task);
        var warm = client.PrefetchAsync(Key, _ => late.Task);
        client.Clear();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Timeout));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => warm.WaitAsync(Timeout));
        Assert.Null(client.GetData(Key));
        Assert.Equal("Bob", await client.FetchAsync(Key, _ => Task.FromResult("Bob")));
        late.SetResult("Alice");
        Assert.Equal("Bob", client.GetData(Key));
    }

    [Fact]
    public async Task Unobserved_invalidation_during_a_read_leaves_the_result_stale()
    {
        using var scope = new ClientScope(o => o.StaleTime = TimeSpan.FromHours(1));
        var client = scope.Client;
        var response = new TaskCompletionSource<string>();
        var read = client.FetchAsync(Key, _ => response.Task);
        await client.InvalidateAsync(Key).WaitAsync(Timeout);
        response.SetResult("first");
        Assert.Equal("first", await read);
        Assert.Equal("first", client.GetData(Key));
        Assert.Equal("second", await client.FetchAsync(Key, _ => Task.FromResult("second")));
    }

    [Fact]
    public async Task Disposing_the_scope_cancels_pending_work_and_prevents_further_reads()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        var late = new TaskCompletionSource<string>();
        var operation = CancellationToken.None;
        var read = client.FetchAsync(Key, token =>
        {
            operation = token;
            return late.Task;
        });
        scope.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Timeout));
        Assert.True(operation.IsCancellationRequested);
        late.SetResult("late");
        Assert.Throws<ObjectDisposedException>(() => client.GetData(Key));
    }
}
