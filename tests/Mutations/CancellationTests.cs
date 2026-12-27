using System.Globalization;
using System.Runtime.CompilerServices;

namespace BlazorQueries.Mutations.Tests;

public sealed class CancellationTests
{
    private static readonly QueryKey<string> Key = new("users.all");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Canceling_a_write_releases_the_callers_context_while_the_service_is_pending(bool hasResult) =>
        MutationHost.RunAsync(async (_, form) =>
        {
            var service = new TaskCompletionSource<string>();
            using var caller = new CancellationTokenSource();
            var (owner, submission) = Submit(form, service.Task, hasResult, caller.Token);
            caller.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => submission);
            await Task.Yield();
            GC.Collect();
            Assert.False(owner.IsAlive);
            service.SetResult("late");
        });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Owner, Task Submission) Submit(Form form, Task<string> service,
        bool hasResult, CancellationToken token)
    {
        var context = new AsyncLocal<object?> { Value = new object() };
        var owner = new WeakReference(context.Value);
        Task<string> ExecuteAsync(int id, CancellationToken ct)
        {
            Assert.Same(owner.Target, context.Value);
            return service;
        }

        var submission = hasResult
            ? form.Rename(ExecuteAsync).ExecuteAsync(42, token)
            : form.Remove(ExecuteAsync).ExecuteAsync(42, token);
        context.Value = null;
        return (owner, submission);
    }

    [Fact]
    public Task Pre_cancellation_skips_the_service_and_invalidation() => MutationHost.RunAsync(async (host, form) =>
    {
        host.Client.SetData(Key, "original");
        int calls = 0;
        var save = form.Rename((_, _) => Task.FromResult((++calls).ToString(CultureInfo.InvariantCulture)),
            o => o.Invalidate(Key));
        var canceled = new CancellationToken(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => save.ExecuteAsync(1, canceled));
        Assert.Equal(0, calls);
        Assert.False(save.IsPending);
        Assert.Null(save.Error);
        Assert.Equal("original", await host.Client.FetchAsync(Key, _ => Task.FromResult("refreshed")));
    });

    [Fact]
    public Task A_service_timeout_is_a_write_error_and_leaves_the_cache_fresh() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(Key, "original");
            var timeout = new TaskCanceledException("timeout", new TimeoutException());
            var save = form.Rename((_, _) => Task.FromException<string>(timeout), o => o.Invalidate(Key));

            Assert.Same(timeout, await Assert.ThrowsAsync<TaskCanceledException>(() => save.ExecuteAsync(1)));
            Assert.Same(timeout, save.Error);
            Assert.True(save.IsError);
            Assert.False(save.IsPending);
            Assert.Equal("original", await host.Client.FetchAsync(Key, _ => Task.FromResult("refreshed")));
        });

    [Fact]
    public Task A_write_without_a_result_records_a_service_timeout() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(Key, "original");
            var timeout = new TaskCanceledException("timeout", new TimeoutException());
            var remove = form.Remove((_, _) => Task.FromException(timeout), o => o.Invalidate(Key));

            Assert.Same(timeout, await Assert.ThrowsAsync<TaskCanceledException>(() => remove.ExecuteAsync(1)));
            Assert.Same(timeout, remove.Error);
            Assert.True(remove.IsError);
            Assert.False(remove.IsPending);
            Assert.Equal("original", await host.Client.FetchAsync(Key, _ => Task.FromResult("refreshed")));
        });

    [Fact]
    public Task Canceling_an_issued_write_invalidates_once_even_if_the_service_ignores_the_token() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(Key, "original");
            using var caller = new CancellationTokenSource();
            var ignored = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var refreshed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var token = CancellationToken.None;
            var reads = 0;
            await host.WatchAsync(Key, _ =>
            {
                reads++;
                return refreshed.Task;
            });
            var remove = form.Remove((_, ct) =>
            {
                token = ct;
                return ignored.Task;
            },
                o => o.Invalidate(Key).Invalidate(new QueryGroup(Key.Name)));
            var submission = remove.ExecuteAsync(1, caller.Token);
            caller.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => submission);
            Assert.True(submission.IsCanceled);
            Assert.True(token.IsCancellationRequested);
            Assert.False(remove.IsPending);
            Assert.False(remove.IsError);
            Assert.Equal(1, reads);
            var joined = host.Client.FetchAsync(Key, _ => throw new InvalidOperationException());
            refreshed.SetResult("reconciled");
            Assert.Equal("reconciled", await joined);
            ignored.SetResult();
            await Task.Yield();
            Assert.Equal(1, reads);
        });

    [Fact]
    public Task Canceling_during_refresh_leaves_the_shared_read_running() => MutationHost.RunAsync(async (host, form) =>
    {
        host.Client.SetData(Key, "original");
        using var caller = new CancellationTokenSource();
        var read = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken token = default;
        int calls = 0;
        await host.WatchAsync(Key, ct =>
        {
            token = ct;
            calls++;
            return read.Task;
        });
        var save = form.Rename((_, _) => Task.FromResult("saved"), o => o.Invalidate(Key));
        var submission = save.ExecuteAsync(1, caller.Token);
        Assert.True(save.IsPending);
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => submission);
        Assert.False(token.IsCancellationRequested);
        Assert.False(save.IsPending);
        Assert.False(save.IsError);
        var joined = host.Client.FetchAsync(Key, _ => throw new InvalidOperationException());
        read.SetResult("current");
        Assert.Equal("current", await joined);
        Assert.Equal(1, calls);
    });

    [Fact]
    public Task Clear_cancels_all_local_waits_and_late_completions_leave_the_new_session_fresh() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            var old = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var tokens = new List<CancellationToken>();
            var save = form.Rename((id, ct) =>
            {
                tokens.Add(ct);
                return id == 1 ? old.Task : Task.FromResult("saved");
            }, o => o.Invalidate(Key));
            var remove = form.Remove((_, ct) =>
            {
                tokens.Add(ct);
                return failed.Task;
            },
                o => o.Invalidate(new QueryGroup(Key.Name)));

            var first = save.ExecuteAsync(1);
            var second = remove.ExecuteAsync(1);
            host.Client.Clear();
            host.Client.SetData(Key, "new session");
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
            Assert.Equal(2, tokens.Count);
            Assert.All(tokens, t => Assert.True(t.IsCancellationRequested));
            Assert.False(save.IsPending || remove.IsPending);
            Assert.False(save.IsError || remove.IsError);

            old.SetResult("obsolete");
            failed.SetException(new HttpRequestException());
            await Task.Yield();
            Assert.Equal("new session", await host.Client.FetchAsync(Key, _ => Task.FromResult("wrong")));
            Assert.Equal("saved", await save.ExecuteAsync(2));
            Assert.Equal("current", await host.Client.FetchAsync(Key, _ => Task.FromResult("current")));
        });

    [Fact]
    public Task Clear_drains_both_reads_and_writes_when_a_token_callback_throws() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            var held = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var save = form.Rename((_, token) =>
            {
                token.Register(() => throw new InvalidOperationException("service callback"));
                return held.Task;
            });
            var other = form.Remove((_, _) => held.Task);
            var read = host.Client.FetchAsync(Key, _ => held.Task);
            var first = save.ExecuteAsync(1);
            var second = other.ExecuteAsync(2);
            Assert.Throws<AggregateException>(host.Client.Clear);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
            held.SetResult("obsolete");
            Assert.False(save.IsError || other.IsError);
            Assert.Null(host.Client.GetData(Key));
        });

    [Fact]
    public Task Clear_wins_over_a_synchronous_service_completion() => MutationHost.RunAsync(async (host, form) =>
    {
        var remove = form.Remove((_, _) =>
        {
            host.Client.Clear();
            host.Client.SetData(Key, "new session");
            return Task.CompletedTask;
        }, o => o.Invalidate(Key));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => remove.ExecuteAsync(1));
        Assert.False(remove.IsError);
        Assert.Equal("new session", await host.Client.FetchAsync(Key, _ => Task.FromResult("wrong")));
    });

    [Fact]
    public Task Clear_while_refreshing_cancels_the_handle_and_discards_the_reply() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(Key, "original");
            var refresh = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            await host.WatchAsync(Key, _ => refresh.Task);
            var rename = form.Rename((_, _) => Task.FromResult("saved"), o => o.Invalidate(Key));
            var write = rename.ExecuteAsync(1);
            Assert.True(rename.IsPending);
            host.Client.Clear();
            host.Client.SetData(Key, "current");
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
            refresh.SetResult("obsolete");
            await Task.Yield();
            Assert.False(rename.IsError);
            Assert.False(rename.IsPending);
            Assert.Equal("current", host.Client.GetData(Key));
        });

    [Fact]
    public Task Canceling_inside_the_service_cannot_turn_a_late_exception_into_an_error() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(Key, "old");
            using var source = new CancellationTokenSource();
            var remove = form.Remove((_, _) =>
            {
                source.Cancel();
                throw new HttpRequestException();
            }, o => o.Invalidate(Key));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => remove.ExecuteAsync(1, source.Token));
            Assert.False(remove.IsError);
            Assert.Equal("updated", await host.Client.FetchAsync(Key, _ => Task.FromResult("updated")));
        });
}
