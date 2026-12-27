using System.Globalization;

namespace FeralBool.BlazorQuery.Client.Tests;

public class ObservationTests
{
    private static readonly QueryKey<string> Key = new("profile");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task A_render_from_before_clear_cannot_activate_an_old_fetcher_on_invalidation()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        var before = client.GetSnapshot(Key);
        client.Clear();
        int calls = 0;
        using var observer = client.Observe(Key,
            _ => Task.FromResult((++calls).ToString(CultureInfo.InvariantCulture)),
            () => { }, before);
        await client.InvalidateAsync(Key);
        await observer.RefetchAsync(before.Session);
        Assert.Equal(0, calls);
        Assert.False(client.TryGetData(Key, out _));
        observer.Update(_ => Task.FromResult("new"));
        await observer.RefetchAsync(client.GetSnapshot(Key).Session);
        Assert.Equal("new", client.GetData(Key));
    }

    [Fact]
    public async Task SetData_resolves_queued_invalidation_and_discards_the_old_result()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        var pending = new TaskCompletionSource<string>();
        var calls = 0;
        using var observer = client.Observe(Key, _ =>
        {
            calls++;
            return pending.Task;
        }, () => { }, client.GetSnapshot(Key));
        var invalidation = client.InvalidateAsync(Key);
        client.SetData(Key, "explicit");
        await invalidation.WaitAsync(Timeout);
        pending.SetResult("ignored");
        Assert.Equal("explicit", client.GetData(Key));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Invalidation_after_a_write_in_the_attachment_gap_requires_a_refresh()
    {
        using var scope = new ClientScope(o => o.StaleTime = TimeSpan.FromMinutes(1));
        var client = scope.Client;
        var before = client.GetSnapshot(Key);
        client.SetData(Key, "stale");
        var invalidated = client.InvalidateAsync(Key);
        Assert.True(invalidated.IsCompletedSuccessfully);
        using var observer = client.Observe(Key, _ => Task.FromResult("new"), () => { }, before);
        Assert.Equal("new", client.GetData(Key));
    }

    [Fact]
    public void Attach_rechecks_the_rendered_value_and_does_not_overwrite_a_newer_success()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        var rendered = client.GetSnapshot(Key);
        Assert.False(rendered.HasData);
        client.SetData(Key, "updated");
        var calls = 0;
        string? displayed = null;
        using var observer = client.Observe(Key,
            _ => Task.FromResult((++calls).ToString(CultureInfo.InvariantCulture)),
            () => displayed = client.GetData(Key), rendered);
        Assert.Equal("updated", displayed);
        Assert.Equal(0, calls);
        client.SetData(Key, "second");
        Assert.Equal("second", displayed);
        observer.Dispose();
        client.SetData(Key, "third");
        Assert.Equal("second", displayed);
    }

    [Fact]
    public async Task Invalidations_during_one_read_await_a_single_follow_up_using_the_current_fetcher()
    {
        using var scope = new ClientScope(o => o.StaleTime = TimeSpan.FromHours(1));
        var client = scope.Client;
        int calls = 0;
        var first = new TaskCompletionSource<string>();
        var second = new TaskCompletionSource<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var observer = client.Observe(Key, _ =>
        {
            calls++;
            return first.Task;
        }, () => { }, client.GetSnapshot(Key));

        var joined = client.FetchAsync(Key, _ => throw new InvalidOperationException());
        var exact = client.InvalidateAsync(Key);
        var family = client.InvalidateAsync(new QueryGroup("profile"));
        observer.Update(_ =>
        {
            calls++;
            started.TrySetResult();
            return second.Task;
        });
        Assert.Equal(1, calls);
        first.SetResult("old");
        Assert.Equal("old", await joined.WaitAsync(Timeout));
        await started.Task.WaitAsync(Timeout);
        Assert.False(exact.IsCompleted);
        Assert.False(family.IsCompleted);
        Assert.True(client.GetSnapshot(Key).IsStale);
        Assert.True(client.GetSnapshot(Key).IsFetching);
        Assert.Equal("old", client.GetData(Key));
        second.SetResult("new");
        await Task.WhenAll(exact, family).WaitAsync(Timeout);
        Assert.Equal(2, calls);
        Assert.Equal("new", client.GetData(Key));
        Assert.False(client.GetSnapshot(Key).IsStale);
    }

    [Fact]
    public async Task Last_detach_drops_a_queued_refresh_but_preserves_an_independent_waiter()
    {
        using var scope = new ClientScope(o => o.StaleTime = TimeSpan.FromHours(1));
        var client = scope.Client;
        var pending = new TaskCompletionSource<string>();
        var operation = CancellationToken.None;
        int calls = 0;
        using var observer = client.Observe(Key, token =>
        {
            calls++;
            operation = token;
            return pending.Task;
        }, () => { }, client.GetSnapshot(Key));
        var read = client.FetchAsync(Key, _ => throw new InvalidOperationException());
        var invalidating = client.InvalidateAsync(Key);
        observer.Dispose();
        await invalidating.WaitAsync(Timeout);
        Assert.False(operation.IsCancellationRequested);
        pending.SetResult("old");
        Assert.Equal("old", await read);
        Assert.True(client.GetSnapshot(Key).IsStale);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Group_invalidation_refreshes_only_active_keys_and_reports_failure_in_the_snapshot()
    {
        using var scope = new ClientScope(o => o.StaleTime = TimeSpan.FromMinutes(1));
        var client = scope.Client;
        var other = new QueryKey<int, int>("profile", 2);
        client.SetData(Key, "saved");
        client.SetData(other, 1);
        var failure = new HttpRequestException();
        using var observer = client.Observe(Key, _ => throw failure, () => { }, client.GetSnapshot(Key));
        using var second = client.Observe(other, _ => Task.FromResult(2), () => { }, client.GetSnapshot(other));
        await client.InvalidateAsync(new QueryGroup("profile")).WaitAsync(Timeout);
        var snapshot = client.GetSnapshot(Key);
        Assert.Same(failure, snapshot.Error);
        Assert.Equal("saved", snapshot.Data);
        Assert.True(snapshot.IsStale);
        Assert.Equal(2, client.GetData(other));
        client.SetData(Key, "fixed");
        Assert.Null(client.GetSnapshot(Key).Error);
        Assert.False(client.GetSnapshot(Key).IsStale);
    }

    [Fact]
    public async Task Canceled_invalidation_wait_leaves_an_observed_refresh_running()
    {
        using var scope = new ClientScope(o => o.StaleTime = TimeSpan.FromHours(1));
        var client = scope.Client;
        client.SetData(Key, "old");
        using var cts = new CancellationTokenSource();
        var pending = new TaskCompletionSource<string>();
        using var observer = client.Observe(Key, _ => pending.Task, () => { }, client.GetSnapshot(Key));
        var invalidation = client.InvalidateAsync(Key, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invalidation.WaitAsync(Timeout));
        Assert.True(client.GetSnapshot(Key).IsFetching);
        var joined = observer.RefetchAsync(client.GetSnapshot(Key).Session);
        pending.SetResult("new");
        await joined.WaitAsync(Timeout);
        Assert.Equal("new", client.GetData(Key));
    }

    [Fact]
    public async Task Clear_resets_mounted_observers_and_old_results_cannot_restart_work()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        var pending = new TaskCompletionSource<string>();
        var calls = 0;
        using var observer = client.Observe(Key, _ =>
            ++calls == 1 ? pending.Task : Task.FromResult("current"), () => { }, client.GetSnapshot(Key));
        var old = client.GetSnapshot(Key);
        var invalidation = client.InvalidateAsync(Key);
        client.Clear();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invalidation.WaitAsync(Timeout));
        pending.SetResult("obsolete");
        await observer.RefetchAsync(old.Session);
        await client.InvalidateAsync(Key);
        var cleared = client.GetSnapshot(Key);
        Assert.NotEqual(old.Session, cleared.Session);
        Assert.False(cleared.IsFetching);
        Assert.False(cleared.HasData);
        Assert.True(cleared.IsStale);
        Assert.Null(cleared.Error);
        Assert.Equal(1, calls);
        await observer.RefetchAsync(cleared.Session);
        Assert.Equal("current", client.GetData(Key));
        observer.Dispose();
        await observer.RefetchAsync(cleared.Session);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Observer_freshness_is_local_and_retention_starts_on_last_detach()
    {
        using var scope = new ClientScope(o => o.GcTime = TimeSpan.FromSeconds(1));
        var client = scope.Client;
        var fresh = TimeSpan.FromMinutes(1);
        int calls = 0;
        Task<string> FetchAsync(CancellationToken _) =>
            Task.FromResult((++calls).ToString(CultureInfo.InvariantCulture));
        client.SetData(Key, "stored");
        using var first = client.Observe(Key, FetchAsync, () => { }, client.GetSnapshot(Key, fresh), fresh);
        Assert.Equal(0, calls);
        using var second = client.Observe(Key, FetchAsync, () => { }, client.GetSnapshot(Key));
        Assert.Equal(1, calls);
        Assert.True(client.GetSnapshot(Key).IsStale);
        Assert.False(client.GetSnapshot(Key, fresh).IsStale);
        second.Dispose();
        scope.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal("1", client.GetData(Key));
        first.Dispose();
        scope.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(client.TryGetData(Key, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => client.GetSnapshot(Key, TimeSpan.FromTicks(-1)));
    }
}
