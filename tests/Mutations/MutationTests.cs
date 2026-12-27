using System.Globalization;

namespace FeralBool.BlazorQuery.Mutations.Tests;

public sealed class MutationTests
{
    private static readonly QueryKey<int, string> First = new("users", 1);
    private static readonly QueryKey<int, string> Second = new("users", 2);
    private static readonly QueryGroup Users = new("users");
    private static readonly QueryKey<string> Favorites = new("favorites");

    [Fact]
    public Task An_accepted_write_blocks_resubmission_through_the_last_refresh() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            var calls = new List<int>();
            var saved = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var refreshing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var refreshed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            host.Client.SetData(First, "old");
            await host.WatchAsync(First, _ =>
            {
                refreshing.SetResult();
                return refreshed.Task;
            });
            var rename = form.Rename((id, _) =>
            {
                calls.Add(id);
                return saved.Task;
            }, o => o.Invalidate(First));

            var write = rename.ExecuteAsync(1);
            Assert.True(rename.IsPending);
            await Assert.ThrowsAsync<InvalidOperationException>(() => rename.ExecuteAsync(2));
            saved.SetResult("returned");
            await refreshing.Task;
            Assert.True(rename.IsPending);
            Assert.False(write.IsCompleted);
            await Assert.ThrowsAsync<InvalidOperationException>(() => rename.ExecuteAsync(3));
            Assert.False(rename.IsError);
            refreshed.SetResult("refreshed");
            Assert.Equal("returned", await write);
            Assert.False(rename.IsPending);
            Assert.Equal([1], calls);
            Assert.Equal("refreshed", host.Client.GetData(First));
        });

    [Fact]
    public Task Exact_and_group_overlaps_refresh_each_active_key_once_and_defer_inactive_reads() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            var groupOnly = new QueryKey<int, string>("users", 3);
            var unrelated = new QueryKey<string>("Users");
            var inactive = new QueryKey<int, string>("users", 4);
            var calls = new Dictionary<QueryKey<string>, int>();
            foreach (var key in new QueryKey<string>[] { First, Second, groupOnly, Favorites, unrelated })
            {
                host.Client.SetData(key, "before");
                calls[key] = 0;
                await host.WatchAsync(key,
                    _ => Task.FromResult((++calls[key]).ToString(CultureInfo.InvariantCulture)));
            }
            await host.WatchAsync(First,
                _ => Task.FromResult((++calls[First]).ToString(CultureInfo.InvariantCulture)));
            host.Client.SetData(inactive, "before");
            int configurations = 0;
            MutationOptions<int>? captured = null;
            var rename = form.Rename((_, _) => Task.FromResult("saved"), options =>
            {
                configurations++;
                captured = options;
                Assert.Same(options, options.Invalidate(First).Invalidate(Users).Invalidate(Second)
                    .Invalidate(new QueryGroup("users")).Invalidate(Favorites).Invalidate(new QueryKey<string>("favorites")));
            });
            captured!.Invalidate(unrelated);
            for (int i = 1; i <= 2; i++)
            {
                await rename.ExecuteAsync(1);
                Assert.Equal(i, calls[First]);
                Assert.Equal(i, calls[Second]);
                Assert.Equal(i, calls[groupOnly]);
                Assert.Equal(i, calls[Favorites]);
                Assert.Equal(0, calls[unrelated]);
            }
            Assert.Equal(1, configurations);
            Assert.Equal("before", host.Client.GetData(inactive));
            Assert.Equal("after", await host.Client.FetchAsync(inactive, _ => Task.FromResult("after")));
        });

    [Fact]
    public Task A_write_during_a_read_awaits_exactly_one_follow_up() => MutationHost.RunAsync(async (host, form) =>
    {
        var first = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        await host.WatchAsync(First, _ =>
        {
            if (++reads == 1)
            {
                return first.Task;
            }

            started.SetResult();
            return next.Task;
        });
        var remove = form.Remove((_, _) => Task.CompletedTask, o => o.Invalidate(Users).Invalidate(First));
        var pending = remove.ExecuteAsync(1);
        Assert.Equal(1, reads);
        first.SetResult("old");
        await started.Task;
        Assert.True(remove.IsPending);
        next.SetResult("new");
        await pending;
        Assert.Equal(2, reads);
        Assert.Equal("new", host.Client.GetData(First));
    });

    [Fact]
    public Task Removal_preserves_the_original_failure_and_retry_clears_it() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            int calls = 0;
            var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var rejected = new HttpRequestException("rejected");
            host.Client.SetData(Favorites, "one");
            var remove = form.Remove((_, _) => ++calls == 1 ? Task.FromException(rejected) : retry.Task,
                o => o.Invalidate(Favorites));
            Assert.Same(rejected, await Assert.ThrowsAsync<HttpRequestException>(() => remove.ExecuteAsync(1)));
            Assert.Same(rejected, remove.Error);
            Assert.True(remove.IsError);
            Assert.False(remove.IsPending);
            Assert.Equal("one", await host.Client.FetchAsync(Favorites, _ => Task.FromResult("zero")));
            var pending = remove.ExecuteAsync(1);
            Assert.Null(remove.Error);
            Assert.True(remove.IsPending);
            await Assert.ThrowsAsync<InvalidOperationException>(() => remove.ExecuteAsync(1));
            retry.SetResult();
            await pending;
            Assert.Equal(2, calls);
            Assert.False(remove.IsPending);
            Assert.Equal("zero", await host.Client.FetchAsync(Favorites, _ => Task.FromResult("zero")));
        });

    [Fact]
    public Task Refresh_failure_leaves_the_save_successful_and_the_query_retryable() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            host.Client.SetData(First, "old");
            var failed = new HttpRequestException("refresh failed");
            int reads = 0;
            var viewer = await host.WatchAsync(First, _ =>
                ++reads == 1 ? throw failed : Task.FromResult("new"));
            var rename = form.Rename((_, _) => Task.FromResult("saved"), o => o.Invalidate(First));
            Assert.Equal("saved", await rename.ExecuteAsync(1));
            Assert.Null(rename.Error);
            await UntilAsync(() => viewer.Result.IsError);
            Assert.Same(failed, viewer.Result.Error);
            Assert.Equal("old", viewer.Result.Data);
            await viewer.Result.RefetchAsync();
            await UntilAsync(() => viewer.Result.Data == "new");
            Assert.False(viewer.Result.IsError);
        });

    [Fact]
    public Task Navigation_does_not_cancel_a_save_and_an_independent_handle_can_run() =>
        MutationHost.RunAsync(async (host, form) =>
        {
            var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationToken token = default;
            host.Client.SetData(First, "old");
            var save = form.Rename((_, ct) =>
            {
                token = ct;
                return pending.Task;
            }, o => o.Invalidate(First));
            var remove = form.Remove((_, _) => Task.CompletedTask);
            var write = save.ExecuteAsync(1);
            await remove.ExecuteAsync(2);
            Assert.True(save.IsPending);
            Assert.False(remove.IsPending);
            host.Remove(form);
            var viewer = await host.WatchAsync(First, _ => Task.FromResult("updated"));
            Assert.Equal("old", viewer.Result.Data);
            Assert.False(token.IsCancellationRequested);
            pending.SetResult("new");
            Assert.Equal("new", await write);
            await UntilAsync(() => viewer.Result.Data == "updated");
        });

    [Fact]
    public Task Read_retries_do_not_repeat_a_synchronously_failed_write() => MutationHost.RunAsync(async (_, form) =>
    {
        int calls = 0;
        var failed = new HttpRequestException();
        var rename = form.Rename((_, _) =>
        {
            calls++;
            throw failed;
        });
        Assert.Same(failed, await Assert.ThrowsAsync<HttpRequestException>(() => rename.ExecuteAsync(1)));
        Assert.Same(failed, rename.Error);
        Assert.False(rename.IsPending);
        Assert.Equal(1, calls);
    }, retries: 2);

    [Fact]
    public Task Concurrent_submissions_have_one_winner() => MutationHost.RunAsync(async (_, form) =>
    {
        int calls = 0;
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rename = form.Rename((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return release.Task;
        });
        Task<string>[] attempts = new Task<string>[32];
        Parallel.For(0, attempts.Length, i => attempts[i] = rename.ExecuteAsync(i));
        release.SetResult("saved");
        var winner = Assert.Single(attempts, task => !task.IsFaulted);
        Assert.Equal("saved", await winner);
        foreach (var attempt in attempts.Where(task => task != winner))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => attempt);
        }

        Assert.Equal(1, calls);
        Assert.False(rename.IsError);
    });

    [Fact]
    public Task Invalid_delegates_and_targets_are_rejected_on_configuration() => MutationHost.RunAsync((_, form) =>
    {
        Assert.Throws<ArgumentNullException>(() => form.Remove(null!));
        Assert.Throws<ArgumentNullException>(() => form.Rename(null!));
        Assert.Throws<ArgumentNullException>(() => form.Remove((_, _) => Task.CompletedTask, o => o.Invalidate(null!)));
        return Task.CompletedTask;
    });

    private static async Task UntilAsync(Func<bool> ready)
    {
        for (int i = 0; i < 1000 && !ready(); i++)
        {
            await Task.Yield();
        }

        Assert.True(ready());
    }
}
