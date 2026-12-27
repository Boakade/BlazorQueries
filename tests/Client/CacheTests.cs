using System.Runtime.CompilerServices;

namespace BlazorQueries.Client.Tests;

public class CacheTests
{
    private sealed record Profile(string Name);
    private static readonly QueryKey<int, Profile> User = new("users.by-id", 42);
    private static readonly QueryKey<int> Count = new("unread");
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_last_attempt_releases_the_callers_fetch_delegate_while_the_service_is_pending(bool cancelable)
    {
        using var scope = new ClientScope();
        using var caller = new CancellationTokenSource();
        var service = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (owner, read) = StartRead(scope.Client, service.Task, cancelable ? caller.Token : CancellationToken.None);

        GC.Collect();
        Assert.False(owner.IsAlive);
        Assert.False(read.IsCompleted);
        service.SetResult(42);
        Assert.Equal(42, await read);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Owner, Task<int> Read) StartRead(IQueryClient client, Task<int> service,
        CancellationToken token)
    {
        var owner = new Reader(service);
        return (new WeakReference(owner), client.FetchAsync(Count, owner.FetchAsync, token));
    }

    private sealed class Reader(Task<int> service)
    {
        public Task<int> FetchAsync(CancellationToken token) => service;
    }

    [Fact]
    public void Idle_entries_release_their_values_without_another_lookup()
    {
        using var scope = new ClientScope();
        var value = CacheProfile(scope.Client);
        GC.Collect();
        Assert.True(value.IsAlive);
        scope.Clock.Advance(5 * Minute);
        GC.Collect();
        Assert.False(value.IsAlive);
        GC.KeepAlive(scope);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CacheProfile(IQueryClient client)
    {
        var profile = new Profile("Ada");
        client.SetData(User, profile);
        return new WeakReference(profile);
    }

    [Fact]
    public void The_expiry_timer_does_not_retain_the_first_callers_context()
    {
        using var client = new QueryClient(new QuerySettings(Minute, Minute, 0, true), TimeProvider.System);
        var caller = StartExpiryTimer(client);
        GC.Collect();
        Assert.False(caller.IsAlive);
        Assert.Equal(1, client.GetData(Count));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference StartExpiryTimer(IQueryClient client)
    {
        var context = new AsyncLocal<object?> { Value = new object() };
        var caller = new WeakReference(context.Value);
        client.SetData(Count, 1);
        context.Value = null;
        return caller;
    }

    [Fact]
    public async Task An_abandoned_refresh_cannot_retain_an_expired_profile()
    {
        using var scope = new ClientScope();
        var profile = CacheProfile(scope.Client);
        var service = new TaskCompletionSource<Profile>();
        using var caller = new CancellationTokenSource();
        var refresh = scope.Client.FetchAsync(User, _ => service.Task, caller.Token);
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh);
        scope.Clock.Advance(5 * Minute);
        Assert.False(scope.Client.TryGetData(User, out _));
        GC.Collect();
        Assert.False(profile.IsAlive);
        service.SetResult(new Profile("Late"));
    }

    [Fact]
    public async Task Wall_clock_adjustments_do_not_change_freshness_or_overflow_retention()
    {
        var clock = new AdjustableClock();
        using var client = new QueryClient(new QuerySettings(Minute, 5 * Minute, 0, true), clock);
        client.SetData(Count, 1);
        clock.Utc = DateTimeOffset.MaxValue;
        Assert.Equal(1, await client.FetchAsync(Count, _ => Task.FromResult(2)));
        clock.Elapsed = Minute;
        Assert.Equal(2, await client.FetchAsync(Count, _ => Task.FromResult(2)).WaitAsync(TimeSpan.FromSeconds(2)));
        clock.Utc = DateTimeOffset.MinValue;
        clock.Elapsed = 6 * Minute;
        Assert.False(client.TryGetData(Count, out _));
    }

    private sealed class AdjustableClock : TimeProvider
    {
        public DateTimeOffset Utc { get; set; } = DateTimeOffset.UnixEpoch;
        public TimeSpan Elapsed { get; set; }
        public override DateTimeOffset GetUtcNow() => Utc;
        public override long GetTimestamp() => Elapsed.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    [Fact]
    public void Misses_are_distinct_from_cached_defaults()
    {
        using var scope = new ClientScope();
        IQueryClient client = scope.Client;
        var optional = new QueryKey<Profile?>("optional");
        var flag = new QueryKey<bool>("flag");
        Assert.Null(client.GetData(User));
        Assert.False(client.TryGetData(User, out _));
        Assert.Equal(0, client.GetData(Count));
        Assert.False(client.TryGetData(Count, out var missing));
        Assert.Equal(0, missing);
        client.SetData(Count, 0);
        client.SetData(optional, null);
        client.SetData(flag, false);
        Assert.True(client.TryGetData(Count, out var count));
        Assert.Equal(0, count);
        Assert.True(client.TryGetData(optional, out var stored));
        Assert.Null(stored);
        Assert.True(client.TryGetData(flag, out var enabled));
        Assert.False(enabled);
        client.Clear();
        Assert.False(client.TryGetData(Count, out _));
        Assert.False(client.TryGetData(optional, out _));
    }

    [Fact]
    public async Task Lookups_never_start_work_or_move_the_eviction_deadline()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        int calls = 0;
        var response = new TaskCompletionSource<Profile>();
        var pending = client.FetchAsync(User, (id, ct) =>
        {
            calls++;
            return response.Task;
        });

        for (int i = 0; i < 100; i++)
        {
            Assert.Null(client.GetData(User));
            Assert.False(client.TryGetData(User, out _));
        }
        scope.Clock.Advance(6 * Minute);
        var ada = new Profile("Ada");
        response.SetResult(ada);
        Assert.Same(ada, await pending);
        scope.Clock.Advance(4 * Minute);
        for (int i = 0; i < 100; i++)
        {
            Assert.Same(ada, client.GetData(new QueryKey<int, Profile>("users.by-id", 42)));
            Assert.True(client.TryGetData(User, out var value));
            Assert.Same(ada, value);
        }

        await client.InvalidateAsync(User);
        Assert.Equal(1, calls);
        scope.Clock.Advance(Minute);
        Assert.Null(client.GetData(User));
        Assert.False(client.TryGetData(User, out _));
    }

    [Fact]
    public async Task Refresh_and_repeated_failures_keep_the_last_success()
    {
        using var scope = new ClientScope();
        var client = scope.Client;
        var ada = new Profile("Ada");
        client.SetData(User, ada);

        for (int i = 0; i < 2; i++)
        {
            var pending = new TaskCompletionSource<Profile>();
            var refresh = client.FetchAsync(User, _ => pending.Task);
            Assert.Same(ada, client.GetData(User));
            Assert.True(client.TryGetData(User, out var value));
            Assert.Same(ada, value);
            var error = new HttpRequestException();
            pending.SetException(error);
            Assert.Same(error, await Assert.ThrowsAsync<HttpRequestException>(() => refresh));
            Assert.True(client.TryGetData(User, out var previous));
            Assert.Same(ada, previous);
            Assert.Same(ada, client.GetData(User));
        }
    }

    [Fact]
    public async Task Freshness_expires_at_the_exact_boundary_and_idle_time_never_polls()
    {
        using var scope = new ClientScope(o => o.StaleTime = Minute);
        var client = scope.Client;
        int calls = 0;
        Task<int> FetchAsync(CancellationToken _) => Task.FromResult(++calls);
        await client.PrefetchAsync(Count, FetchAsync);
        scope.Clock.Advance(Minute - TimeSpan.FromTicks(1));
        Assert.Equal(1, await client.FetchAsync(Count, FetchAsync));
        scope.Clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(1, calls);
        Assert.Equal(2, await client.FetchAsync(Count, FetchAsync));
    }

    [Fact]
    public async Task Exact_and_group_invalidation_leave_unobserved_keys_stale_without_fetching()
    {
        using var scope = new ClientScope(o => o.StaleTime = Minute);
        var client = scope.Client;
        var a = new QueryKey<int, int>("users", 1);
        var b = new QueryKey<int, int>("users", 2);
        var c = new QueryKey<string>("users");
        var other = new QueryKey<int>("Users");
        client.SetData(a, 1);
        client.SetData(b, 2);
        client.SetData(c, "old");
        client.SetData(other, 3);
        await client.InvalidateAsync(new QueryKey<int, int>("users", 1));
        Assert.Equal(1, client.GetData(a));
        Assert.Equal(11, await client.FetchAsync(a, _ => Task.FromResult(11)));
        Assert.Equal(2, await client.FetchAsync(b, _ => Task.FromResult(12)));
        await client.InvalidateAsync(new QueryGroup("users"));
        Assert.Equal(11, client.GetData(a));
        Assert.Equal(2, client.GetData(b));
        Assert.Equal("old", client.GetData(c));
        Assert.Equal(21, await client.FetchAsync(a, _ => Task.FromResult(21)));
        Assert.Equal(22, await client.FetchAsync(b, _ => Task.FromResult(22)));
        Assert.Equal("new", await client.FetchAsync(c, _ => Task.FromResult("new")));
        Assert.Equal(3, await client.FetchAsync(other, _ => Task.FromResult(4)));
    }

    [Fact]
    public async Task Zero_retention_releases_data_but_still_delivers_the_response()
    {
        using var scope = new ClientScope(o => o.GcTime = TimeSpan.Zero);
        var client = scope.Client;
        client.SetData(Count, 1);
        Assert.False(client.TryGetData(Count, out _));
        Assert.Equal(2, await client.FetchAsync(Count, _ => Task.FromResult(2)));
        Assert.False(client.TryGetData(Count, out _));
        using var observer = client.Observe(Count, _ => Task.FromResult(3), () => { }, client.GetSnapshot(Count));
        Assert.Equal(3, client.GetData(Count));
        observer.Dispose();
        Assert.False(client.TryGetData(Count, out _));
    }

    [Fact]
    public void Replacing_a_value_restarts_only_its_own_unused_retention()
    {
        using var scope = new ClientScope(o => o.GcTime = Minute);
        var client = scope.Client;
        client.SetData(Count, 1);
        client.SetData(User, new Profile("Ada"));
        scope.Clock.Advance(Minute / 2);
        client.SetData(Count, 2);
        scope.Clock.Advance(Minute / 2);
        Assert.Null(client.GetData(User));
        Assert.Equal(2, client.GetData(Count));
        scope.Clock.Advance(Minute / 2);
        Assert.False(client.TryGetData(Count, out _));
    }
}
