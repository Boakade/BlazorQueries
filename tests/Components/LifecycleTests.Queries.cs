using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Xunit;

namespace FeralBool.BlazorQuery.Components.Tests;

public sealed partial class LifecycleTests
{
    private static readonly QueryKey<int, string> First = new("pages", 1);
    private static readonly QueryKey<int, string> Second = new("pages", 2);
    private static readonly QueryOptions Fresh = new() { StaleTime = TimeSpan.FromMinutes(1) };
    private static readonly QueryOptions Paged = new() { KeepPreviousData = true };

    private sealed class Page : QueryComponentBase
    {
        public QueryKey<int, string> Key { get; set; } = First;
        public QueryOptions? Options { get; set; }
        public Func<int, CancellationToken, Task<string>> Fetch { get; set; } = (_, _) => Task.FromResult("loaded");
        public QueryResult<string> Result { get; private set; } = null!;
        public bool Duplicate { get; set; }
        public bool Hidden { get; set; }
        public bool Multiple { get; set; }

        public Task ShowAsync() => SetParametersAsync(ParameterView.Empty);

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (Hidden)
            {
                return;
            }

            Result = UseQuery(Key, Fetch, Options);
            if (Duplicate)
            {
                UseQuery(new QueryKey<int, string>(Key.Name, Key.Argument), Fetch, Fresh);
            }

            if (Multiple)
            {
                UseQuery(Second, Fetch, Options);
            }

            builder.AddContent(0, Result.Data);
        }
    }

    [Fact]
    public Task Reattaching_a_fresh_page_reuses_data_and_invalidates_once() => RunAsync(async (display, _) =>
    {
        var page = display.Add<Page>();
        page.Options = Fresh;
        var calls = 0;
        page.Fetch = (_, _) => Task.FromResult($"result {++calls}");
        await page.ShowAsync();
        await UntilAsync(() => page.Result.Data == "result 1");

        for (var i = 0; i < 3; i++)
        {
            page.Hidden = true;
            await page.ShowAsync();
            page.Hidden = false;
            await page.ShowAsync();
            Assert.Equal("result 1", page.Result.Data);
            Assert.False(page.Result.IsFetching);
        }

        await display.Client.InvalidateAsync(First);
        await UntilAsync(() => page.Result.Data == "result 2");
        Assert.Equal(2, calls);
    });

    [Fact]
    public Task Equal_options_share_one_read_and_conflicting_options_name_the_query() =>
        RunAsync(async (display, probe) =>
        {
            var page = display.Add<Page>();
            page.Duplicate = true;
            page.Options = new() { StaleTime = Fresh.StaleTime };
            await page.ShowAsync();
            Assert.Single(probe.Active);
            page.Options = null;
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(page.ShowAsync);
            Assert.Contains(First.Name, exception.Message);
        });

    [Fact]
    public Task Different_freshness_windows_share_data_and_only_the_stale_observer_starts_a_request() =>
        RunAsync(async (display, probe) =>
        {
            display.Client.SetData(First, "cached");
            var fresh = display.Add<Page>();
            fresh.Options = Fresh;
            var stale = display.Add<Page>();
            int calls = 0;
            var response = new TaskCompletionSource<string>();
            fresh.Fetch = stale.Fetch = (_, _) =>
            {
                calls++;
                return response.Task;
            };
            await fresh.ShowAsync();
            Assert.False(fresh.Result.IsFetching);
            Assert.Equal(0, calls);
            await stale.ShowAsync();
            await UntilAsync(() => fresh.Result.IsFetching);
            Assert.False(fresh.Result.IsStale);
            Assert.True(stale.Result.IsStale);
            response.SetResult("updated");
            await UntilAsync(() => fresh.Result.Data == "updated" && stale.Result.Data == "updated");
            Assert.Equal(1, calls);
            Assert.Equal(2, probe.Active.Count);
        });

    [Fact]
    public Task First_attachment_uses_the_latest_policy_and_fetcher_for_the_same_key() => RunAsync(async (display, _) =>
    {
        display.Client.SetData(First, "old");
        var page = display.Add<Page>();
        page.Options = Fresh;
        page.Fetch = (_, _) => Task.FromResult("obsolete");
        var gate = display.HoldNextDisplay();
        await page.ShowAsync();
        var next = display.HoldNextDisplay();
        page.Options = null;
        page.Fetch = (_, _) => Task.FromResult("new");
        await page.ShowAsync();
        gate.SetResult();
        next.SetResult();
        await UntilAsync(() => page.Result.Data == "new");
        Assert.False(page.Result.IsFetching);
    });

    [Fact]
    public Task A_failed_invalidated_refresh_between_render_and_attachment_is_not_repeated() =>
        RunAsync(async (display, probe) =>
        {
            display.Client.SetData(First, "saved");
            var first = display.Add<Page>();
            var second = display.Add<Page>();
            first.Options = second.Options = Fresh;
            var response = new TaskCompletionSource<string>();
            int calls = 0;
            first.Fetch = second.Fetch = (_, _) =>
            {
                calls++;
                return response.Task;
            };
            await first.ShowAsync();
            var refresh = display.Client.InvalidateAsync(First);
            var gate = display.HoldNextDisplay();
            await second.ShowAsync();
            Assert.True(second.Result.IsFetching);
            Assert.Single(probe.Active);

            var failure = new HttpRequestException();
            response.SetException(failure);
            await refresh;
            await UntilAsync(() => first.Result.IsError);
            gate.SetResult();
            await UntilAsync(() => second.Result.IsError);
            Assert.Equal(1, calls);
            foreach (var page in new[] { first, second })
            {
                Assert.Equal("saved", page.Result.Data);
                Assert.Same(failure, page.Result.Error);
                Assert.True(page.Result.IsStale);
            }

            response = new();
            var retry = second.Result.RefetchAsync();
            response.SetResult("recovered");
            await retry;
            await UntilAsync(() => first.Result.Data == "recovered" && second.Result.Data == "recovered");
            Assert.Equal(2, calls);
        });

    [Fact]
    public Task A_failed_prefetch_does_not_show_an_error_while_the_initial_read_is_scheduled() =>
        RunAsync(async (display, _) =>
        {
            await display.Client.PrefetchAsync(First, _ => Task.FromException<string>(new HttpRequestException()));
            var page = display.Add<Page>();
            var failure = new HttpRequestException();
            page.Fetch = (_, _) => Task.FromException<string>(failure);
            var gate = display.HoldNextDisplay();
            await page.ShowAsync();
            var initial = page.Result;
            gate.SetResult();
            Assert.True(initial.IsLoading);
            Assert.False(initial.HasData);
            Assert.False(initial.IsError);
            await UntilAsync(() => page.Result.Error == failure);
            Assert.False(page.Result.IsFetching);
        });

    [Fact]
    public Task Repeated_refresh_failures_preserve_success_and_a_new_delegate_handles_retry() =>
        RunAsync(async (display, _) =>
        {
            var page = display.Add<Page>();
            await page.ShowAsync();
            await UntilAsync(() => page.Result.HasData);
            var timestamp = page.Result.UpdatedAt;
            var retry = page.Result;
            int attempts = 0;
            page.Fetch = (_, _) =>
                throw new HttpRequestException((++attempts).ToString(CultureInfo.InvariantCulture));
            await page.ShowAsync();
            foreach (var n in new[] { 1, 2 })
            {
                await retry.RefetchAsync();
                await UntilAsync(() => page.Result.Error?.Message == n.ToString(CultureInfo.InvariantCulture));
                Assert.False(page.Result.IsFetching);
                Assert.True(page.Result.IsStale);
                Assert.Equal("loaded", page.Result.Data);
                Assert.Equal(timestamp, page.Result.UpdatedAt);
            }
            page.Fetch = (id, _) => Task.FromResult($"user {id}");
            await page.ShowAsync();
            await retry.RefetchAsync();
            await UntilAsync(() => page.Result.Data == "user 1");
            Assert.False(page.Result.IsError);
            Assert.Equal(2, attempts);
        });

    [Fact]
    public Task Page_failure_clears_previous_rows_without_writing_them_to_cache() => RunAsync(async (display, _) =>
    {
        var page = display.Add<Page>();
        page.Options = Paged;
        await page.ShowAsync();
        await UntilAsync(() => page.Result.HasData);
        var reply = new TaskCompletionSource<string>();
        page.Key = Second;
        page.Fetch = (_, _) => reply.Task;
        await page.ShowAsync();
        await page.ShowAsync();
        Assert.True(page.Result.IsPlaceholderData);
        Assert.True(page.Result.IsFetching);
        Assert.False(page.Result.IsLoading);
        Assert.Null(page.Result.UpdatedAt);
        Assert.True(page.Result.TryGetData(out var rows));
        Assert.Equal("loaded", rows);
        Assert.False(display.Client.TryGetData(Second, out var cached));
        reply.SetException(new HttpRequestException());
        await UntilAsync(() => page.Result.IsError);
        Assert.False(page.Result.HasData);
        Assert.False(page.Result.IsPlaceholderData);
        Assert.Equal("loaded", display.Client.GetData(First));
    });

    [Fact]
    public Task An_evicted_page_cannot_supply_its_own_placeholder() => RunAsync(async (display, _) =>
    {
        var page = display.Add<Page>();
        page.Options = Paged;
        await page.ShowAsync();
        await UntilAsync(() => page.Result.HasData);
        page.Fetch = (_, _) => new TaskCompletionSource<string>().Task;
        page.Key = Second;
        await page.ShowAsync();
        Assert.True(page.Result.IsPlaceholderData);
        page.Key = First;
        await page.ShowAsync();
        Assert.True(page.Result.IsLoading);
        Assert.False(page.Result.IsPlaceholderData);
    }, options => options.GcTime = TimeSpan.Zero);

    [Fact]
    public Task A_keyed_search_change_starts_empty_and_drops_late_results() => RunAsync(async (display, probe) =>
    {
        var search = display.Add<Page>();
        search.Options = Paged;
        await search.ShowAsync();
        await UntilAsync(() => search.Result.HasData);
        var pending = new TaskCompletionSource<string>();
        search.Key = Second;
        search.Fetch = (_, _) => pending.Task;
        await search.ShowAsync();
        Assert.True(search.Result.IsPlaceholderData);
        display.Remove(search);
        var replacement = display.Add<Page>();
        replacement.Options = Paged;
        replacement.Key = new(First.Name, 3);
        var current = new TaskCompletionSource<string>();
        replacement.Fetch = (_, _) => current.Task;
        await replacement.ShowAsync();
        pending.SetResult("wrong term");
        await Task.Yield();
        Assert.True(replacement.Result.IsLoading);
        Assert.False(replacement.Result.HasData);
        Assert.Equal(replacement.Key, Assert.Single(probe.Active).Key);
        current.SetResult("current term");
        await UntilAsync(() => replacement.Result.Data == "current term");
    });

    [Fact]
    public Task A_background_cache_write_rerenders_the_component_on_the_dispatcher() =>
        RunAsync(async (display, _) =>
        {
            var page = display.Add<Page>();
            await page.ShowAsync();
            await UntilAsync(() => page.Result.HasData);
            await Task.Run(() => display.Client.SetData(First, "from background"));
            await UntilAsync(() => page.Result.Data == "from background");
            Assert.True(display.Dispatcher.CheckAccess());
        });

    [Fact]
    public Task A_removed_or_ambiguous_pager_cannot_supply_previous_rows() => RunAsync(async (display, _) =>
    {
        var page = display.Add<Page>();
        page.Options = Paged;
        page.Multiple = true;
        await page.ShowAsync();
        await UntilAsync(() => page.Result.HasData);
        page.Multiple = false;
        page.Fetch = (_, _) => new TaskCompletionSource<string>().Task;
        page.Key = new(First.Name, 3);
        await page.ShowAsync();
        Assert.True(page.Result.IsLoading);
        display.Client.SetData(page.Key, "page 3");
        await UntilAsync(() => page.Result.HasData);
        page.Hidden = true;
        await page.ShowAsync();
        page.Hidden = false;
        page.Key = new(First.Name, 4);
        await page.ShowAsync();
        Assert.True(page.Result.IsLoading);
    });

    [Fact]
    public Task Clear_resets_the_placeholder_and_stale_retry_without_automatic_fetch() => RunAsync(async (display, _) =>
    {
        var page = display.Add<Page>();
        page.Options = Paged;
        await page.ShowAsync();
        await UntilAsync(() => page.Result.HasData);
        var reply = new TaskCompletionSource<string>();
        page.Fetch = (_, _) => reply.Task;
        page.Key = Second;
        await page.ShowAsync();
        var old = page.Result;
        Assert.True(old.IsPlaceholderData);
        display.Client.Clear();
        await UntilAsync(() => !page.Result.IsFetching);
        Assert.False(page.Result.HasData);
        page.Fetch = (_, _) => Task.FromResult("current");
        await page.ShowAsync();
        await old.RefetchAsync();
        Assert.False(display.Client.TryGetData(Second, out var cached));
        await page.Result.RefetchAsync();
        await UntilAsync(() => page.Result.Data == "current");
        reply.SetResult("late");
        await Task.Yield();
        Assert.Equal("current", display.Client.GetData(Second));
    });

    [Fact]
    public Task Retry_between_clear_and_acknowledgement_cannot_call_the_previous_session() =>
        RunAsync(async (display, probe) =>
        {
            display.Client.SetData(First, "cached");
            var page = display.Add<Page>();
            page.Options = Fresh;
            var oldCalls = 0;
            page.Fetch = (_, _) =>
            {
                oldCalls++;
                return Task.FromResult("old");
            };
            await page.ShowAsync();
            display.Client.Clear();
            page.Fetch = (_, _) => Task.FromResult("current");
            var gate = display.HoldNextDisplay();
            await page.ShowAsync();
            var result = page.Result;
            await result.RefetchAsync();
            Assert.Equal(0, oldCalls);
            gate.SetResult();
            await UntilAsync(() => probe.Events.Count(e => e.StartsWith("ack ", StringComparison.Ordinal)) >= 2);
            await result.RefetchAsync();
            await UntilAsync(() => page.Result.Data == "current");
        });

    [Fact]
    public Task An_old_fetcher_cannot_repopulate_a_new_session_during_invalidation() => RunAsync(async (display, _) =>
    {
        var page = display.Add<Page>();
        page.Options = Fresh;
        display.Client.SetData(First, "original");
        await page.ShowAsync();
        display.Client.Clear();
        display.Client.SetData(First, "new session");
        await display.Client.InvalidateAsync(First);
        Assert.Equal("new session", display.Client.GetData(First));
    });

    [Fact]
    public Task Disposing_from_a_fetcher_cancels_the_read_and_skips_remaining_keys() =>
        RunAsync(async (display, probe) =>
        {
            var page = display.Add<Page>();
            page.Multiple = true;
            var calls = new List<CancellationToken>();
            page.Fetch = (_, token) =>
            {
                calls.Add(token);
                page.Dispose();
                return new TaskCompletionSource<string>().Task;
            };
            await page.ShowAsync();
            Assert.True(Assert.Single(calls).IsCancellationRequested);
            Assert.Empty(probe.Active);
        });

    [Fact]
    public Task Cancellation_errors_cannot_leave_a_second_key_subscribed() => RunAsync(async (display, probe) =>
    {
        var page = display.Add<Page>();
        page.Multiple = true;
        var tokens = new List<CancellationToken>();
        page.Fetch = (id, token) =>
        {
            tokens.Add(token);
            if (id == 1)
            {
                token.Register(() => throw new InvalidOperationException());
            }

            return new TaskCompletionSource<string>().Task;
        };
        await page.ShowAsync();
        Assert.Throws<AggregateException>(page.Dispose);
        Assert.Empty(probe.Active);
        Assert.All(tokens, token => Assert.True(token.IsCancellationRequested));
    });
}
