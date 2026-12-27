using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Xunit;

namespace FeralBool.BlazorQuery.Components.Tests;

public sealed partial class LifecycleTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_definition_shares_an_equal_key_with_imperative_reads_and_the_render(bool prefetchFirst) =>
        RunAsync(async (display, _) =>
        {
            var client = display.Client;
            var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            Task<string> FetchAsync(int id, CancellationToken _)
            {
                Assert.Equal(1, id);
                calls++;
                return response.Task;
            }

            var page = display.Add<DefinedPage>();
            page.Query = QueryOptions.Create(First, FetchAsync, Fresh.StaleTime!.Value);
            var equal = new QueryKey<int, string>(First.Name, First.Argument);
            var earlierWarm = prefetchFirst ? client.PrefetchAsync(QueryOptions.Create(equal, FetchAsync))
                : Task.CompletedTask;

            await page.ShowAsync();
            var read = client.FetchAsync(equal, FetchAsync);
            var warm = client.PrefetchAsync(page.Query);
            Assert.Equal(1, calls);
            Assert.True(page.Result.IsFetching);

            response.SetResult("shared");
            Assert.Equal("shared", await read);
            await warm;
            await earlierWarm;
            await UntilAsync(() => page.Result.Data == "shared" && !page.Result.IsFetching);
            Assert.Equal(1, calls);
        });

    [Theory]
    [InlineData(0, null, null, true)]
    [InlineData(60, null, null, false)]
    [InlineData(0, 60, null, false)]
    [InlineData(60, 0, null, true)]
    [InlineData(60, 60, 0, true)]
    [InlineData(0, 0, 60, false)]
    public Task Observer_freshness_takes_precedence_over_definition_then_client(
        int clientSeconds, int? definitionSeconds, int? observerSeconds, bool refresh) =>
        RunAsync(async (display, _) =>
        {
            var client = display.Client;
            client.SetData(First, "cached");
            var page = display.Add<DefinedPage>();
            var calls = 0;
            Task<string> FetchAsync(CancellationToken _)
            {
                calls++;
                return Task.FromResult("updated");
            }

            page.Query = definitionSeconds is { } definition
                ? QueryOptions.Create(First, FetchAsync, TimeSpan.FromSeconds(definition))
                : QueryOptions.Create(First, FetchAsync);
            page.Options = observerSeconds is { } observer
                ? new() { StaleTime = TimeSpan.FromSeconds(observer) }
                : null;
            await page.ShowAsync();

            var expected = refresh ? "updated" : "cached";
            await UntilAsync(() => page.Result.Data == expected && !page.Result.IsFetching);
            Assert.Equal(refresh, page.Result.IsStale);
            Assert.Equal(refresh ? 1 : 0, calls);
        }, options => options.StaleTime = TimeSpan.FromSeconds(clientSeconds));

    [Fact]
    public Task Conditional_observers_can_apply_independent_windows_to_the_same_definition() =>
        RunAsync(async (display, _) =>
        {
            display.Client.SetData(First, "cached");
            var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var query = QueryOptions.Create(First, _ =>
            {
                calls++;
                return response.Task;
            }, Fresh.StaleTime!.Value);

            var fresh = display.Add<DefinedPage>();
            fresh.Query = query;
            await fresh.ShowAsync();
            Assert.False(fresh.Result.IsStale);
            Assert.False(fresh.Result.IsFetching);

            var stale = display.Add<DefinedPage>();
            stale.Query = query;
            stale.Options = new() { StaleTime = TimeSpan.Zero };
            stale.Hidden = true;
            await stale.ShowAsync();
            Assert.Equal(0, calls);

            stale.Hidden = false;
            await stale.ShowAsync();
            await UntilAsync(() => fresh.Result.IsFetching);
            Assert.False(fresh.Result.IsStale);
            Assert.True(stale.Result.IsStale);

            stale.Hidden = true;
            await stale.ShowAsync();
            response.SetResult("shared");
            await UntilAsync(() => fresh.Result.Data == "shared");
            Assert.Equal(1, calls);
        });

    [Fact]
    public Task A_negative_observer_window_is_rejected() => RunAsync(async (display, _) =>
    {
        var page = display.Add<DefinedPage>();
        page.Query = QueryOptions.Create(First, _ => Task.FromResult("unused"));
        page.Options = new() { StaleTime = TimeSpan.FromTicks(-1) };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(page.ShowAsync);
    });

    private sealed class DefinedPage : QueryComponentBase
    {
        public QueryOptions<string> Query { get; set; } = null!;
        public QueryOptions? Options { get; set; }
        public QueryResult<string> Result { get; private set; } = null!;
        public bool Hidden { get; set; }

        public Task ShowAsync() => SetParametersAsync(ParameterView.Empty);

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (Hidden)
            {
                return;
            }

            Result = Options is null ? UseQuery(Query) : UseQuery(Query, Options);
            builder.AddContent(0, Result.Data);
        }
    }
}
