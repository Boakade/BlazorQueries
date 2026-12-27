using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shared;
using Shared.Pages;
using Xunit;

namespace BlazorQueries.Components.Tests;

public sealed partial class LifecycleTests
{
    [Fact]
    public async Task A_custom_client_registration_explains_how_to_enable_query_components()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => DispatchProxy.Create<IQueryClient, CustomClient>());
        services.AddBlazorQueries();
        await using var provider = services.BuildServiceProvider();
        await using var display = new Display(provider);
        await display.Dispatcher.InvokeAsync(() =>
        {
            var error = Assert.Throws<InvalidOperationException>(() => display.Add<ReentrantPanel>());
            Assert.Contains("AddBlazorQueries", error.Message, StringComparison.Ordinal);
        });
    }

    public class CustomClient : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task A_scope_closed_before_display_acknowledgement_leaves_no_partial_subscription()
    {
        await using var provider = new ServiceCollection().AddBlazorQueries().BuildServiceProvider();
        using var scope = provider.CreateScope();
        var errors = new List<Exception>();
        await using var display = new Display(scope.ServiceProvider, errors.Add);
        await display.Dispatcher.InvokeAsync(async () =>
        {
            var panel = display.Add<ReentrantPanel>();
            var gate = display.HoldNextDisplay();
            await panel.SetParametersAsync(ParameterView.Empty);
            scope.Dispose();
            gate.SetResult();
            await UntilAsync(() => errors.Count > 0);
            display.Remove(panel);
            Assert.IsType<ObjectDisposedException>(Assert.Single(errors).GetBaseException());
            Assert.Equal(0, panel.Calls);
        }).WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_render_during_the_first_fetch_does_not_leave_a_subscription_after_disposal()
    {
        await using var provider = new ServiceCollection().AddBlazorQueries().BuildServiceProvider();
        await using var display = new Display(provider);
        await display.Dispatcher.InvokeAsync(async () =>
        {
            var panel = display.Add<ReentrantPanel>();
            var gate = display.HoldNextDisplay();
            await panel.SetParametersAsync(ParameterView.Empty);
            gate.SetResult();
            await UntilAsync(() => panel.Calls == 1);
            display.Remove(panel);
            Assert.True(panel.Token.IsCancellationRequested);
            panel.Reply.SetResult("obsolete");
            await display.Client.InvalidateAsync(ReentrantPanel.Key);
            Assert.Equal(1, panel.Calls);
        }).WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class ReentrantPanel : QueryComponentBase
    {
        internal static readonly QueryKey<string> Key = new("profile");
        internal TaskCompletionSource<string> Reply { get; } = new();
        internal int Calls { get; private set; }
        internal CancellationToken Token { get; private set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddContent(0, UseQuery(Key, FetchAsync).Data);

        private Task<string> FetchAsync(CancellationToken token)
        {
            Token = token;
            if (++Calls == 1)
            {
                StateHasChanged();
            }

            return Reply.Task;
        }
    }

    [Fact]
    public Task Two_updates_in_the_same_display_batch_attach_only_the_last_key() => RunAsync(async (view, probe) =>
    {
        var panel = view.Add<LifecyclePanel>();
        var gate = view.HoldNextDisplay();
        await panel.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(LifecyclePanel.Id)] = 43,
            [nameof(LifecyclePanel.Twice)] = true
        }));
        Assert.Equal(2, view.UpdatesInLastBatch(panel));
        Assert.Empty(probe.Requests);
        gate.SetResult();
        await UntilAsync(() => probe.Requests.Count == 1);
        Assert.Equal(44, Assert.Single(probe.Requests).Id);
        Assert.Equal(44, Assert.Single(probe.Observers).Id);
        Assert.Equal(["ack 1 [43]", "ack 1 [44]"],
            probe.Events.Where(e => e.StartsWith("ack", StringComparison.Ordinal)).Take(2));
    });

    [Fact]
    public Task Skipped_parameter_updates_create_no_pending_reads() => RunAsync(async (view, probe) =>
    {
        var panel = view.Add<LifecyclePanel>();
        Task ShowAsync(int id, bool frozen) => panel.SetParametersAsync(ParameterView.FromDictionary(
            new Dictionary<string, object?>
            {
                [nameof(LifecyclePanel.Id)] = id,
                [nameof(LifecyclePanel.Frozen)] = frozen
            }));
        await ShowAsync(42, false);
        await ShowAsync(43, true);
        await ShowAsync(44, true);
        Assert.Equal(42, Assert.Single(probe.Observers).Id);
        Assert.Single(probe.Requests);
        await ShowAsync(45, false);
        Assert.Equal(45, Assert.Single(probe.Observers).Id);
        Assert.Equal([42, 45], probe.Requests.Select(r => r.Id));
    });

    [Fact]
    public Task Disposal_discards_two_outstanding_display_updates() => RunAsync(async (view, probe) =>
    {
        var panel = view.Add<Panel>();
        await panel.ShowAsync(42);
        await Task.Yield();
        var first = view.HoldNextDisplay();
        await panel.ShowAsync(43);
        var second = view.HoldNextDisplay();
        await panel.ShowAsync(44);
        Assert.Equal(42, Assert.Single(probe.Observers).Id);
        Assert.Contains("render 1 [44] pending 2", probe.Events);
        view.Remove(panel);
        var original = Assert.Single(probe.Requests);
        Assert.True(original.Token.IsCancellationRequested);
        first.SetResult();
        second.SetResult();
        probe.Finish(original, false);
        var replacement = view.Add<Panel>();
        await replacement.ShowAsync(45);
        await Task.Yield();
        Assert.Equal([42, 45], probe.Requests.Select(r => r.Id));
        Assert.Equal(45, Assert.Single(probe.Observers).Id);
        Assert.DoesNotContain(probe.Events.SkipWhile(e => e != "dispose 1"),
            e => e.StartsWith("ack 1 ", StringComparison.Ordinal) ||
                e.StartsWith("render 1 ", StringComparison.Ordinal));
    });

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public async Task Pending_reads_release_a_departed_component(bool shared, int retries)
    {
        var services = new ServiceCollection();
        services.AddBlazorQueries(o => o.RetryCount = retries);
        services.AddProbe();
        using var provider = services.BuildServiceProvider();
        using var display = new Display(provider);
        var probe = provider.GetRequiredService<Probe>();
        var target = await display.Dispatcher.InvokeAsync(() => StartAndDetach(display, shared));
        await display.Dispatcher.InvokeAsync(async () => await Task.Yield());
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(target.IsAlive);
        var held = Assert.Single(probe.Requests);
        Assert.Equal(!shared, held.Token.IsCancellationRequested);
        Assert.False(held.Reply.Task.IsCompleted);
        probe.Finish(held, false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference StartAndDetach(Display display, bool shared)
    {
        var panel = display.Add<Panel>();
        var target = new WeakReference(panel);
        _ = panel.ShowAsync(42);
        if (shared)
        {
            _ = display.Add<Panel>().ShowAsync(42);
        }

        display.Remove(panel);
        return target;
    }

    [Fact]
    public Task Repeated_reads_and_reordered_keys_keep_the_original_requests() => RunAsync(async (view, probe) =>
    {
        var panel = view.Add<Panel>();
        await panel.ShowAsync(42, 42, 43);
        await panel.ShowAsync(43, 42, 42);
        Assert.Equal([42, 43], probe.Requests.Select(r => r.Id));
        Assert.Equal(2, probe.Observers.Count);
        Assert.All(probe.Requests, r => Assert.False(r.Token.IsCancellationRequested));

        await panel.ShowAsync(43);
        Assert.Equal(43, Assert.Single(probe.Observers).Id);
        Assert.True(probe.Requests[0].Token.IsCancellationRequested);
        await panel.ShowAsync();
        Assert.Empty(probe.Observers);
        Assert.True(probe.Requests[1].Token.IsCancellationRequested);
    });

    [Fact]
    public Task Handler_reads_and_old_retries_cannot_reactivate_a_branch() => RunAsync(async (view, probe) =>
    {
        var panel = view.Add<Panel>();
        await panel.ShowAsync(42);
        var old = panel.Profile;
        await panel.ShowAsync();
        await panel.Profile.RefetchAsync();
        await old.RefetchAsync();
        await panel.ShowAsync();
        Assert.Empty(probe.Observers);
        Assert.Single(probe.Requests);
        await panel.ShowAsync(42);
        await old.RefetchAsync().WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(2, probe.Requests.Count);
    });

    [Fact]
    public Task A_success_between_render_and_subscription_is_visible_without_another_request() =>
        RunAsync(async (view, probe) =>
        {
            var first = view.Add<Panel>();
            var second = view.Add<Panel>();
            await first.ShowAsync(42);
            var gate = view.HoldNextDisplay();
            await second.ShowAsync(42);
            Assert.Null(second.Name);
            Assert.Single(probe.Observers);
            probe.Finish(Assert.Single(probe.Requests), false);
            await UntilAsync(() => first.Name != null);
            Assert.Null(second.Name);
            gate.SetResult();
            await UntilAsync(() => second.Name != null);
            Assert.Equal("User 42 #1", second.Name);
            Assert.Equal(2, probe.Observers.Count);
            Assert.Single(probe.Requests);
        });

    [Fact]
    public Task A_hidden_then_restored_pending_read_gets_a_live_request() => RunAsync(async (view, probe) =>
    {
        var panel = view.Add<Panel>();
        await panel.ShowAsync(42);
        await Task.Yield();
        var hide = view.HoldNextDisplay();
        await panel.ShowAsync();
        var show = view.HoldNextDisplay();
        await panel.ShowAsync(42);
        hide.SetResult();
        await UntilAsync(() => probe.Observers.Count == 0);
        show.SetResult();
        await UntilAsync(() => probe.Observers.Count == 1);
        Assert.Equal(2, probe.Requests.Count);
        probe.Finish(probe.Requests[1], false);
        await UntilAsync(() => panel.Name != null);
        probe.Finish(probe.Requests[0], false);
        await Task.Yield();
        await panel.ShowAsync(42);
        Assert.Equal("User 42 #2", panel.Name);
    });

    [Fact]
    public Task Disposal_ignores_queued_updates_and_late_service_replies() => RunAsync(async (view, probe) =>
    {
        var panel = view.Add<Panel>();
        await panel.ShowAsync(42);
        var before = panel.Renders;
        view.Remove(panel);
        var request = Assert.Single(probe.Requests);
        Assert.True(request.Token.IsCancellationRequested);
        probe.Finish(request, false);
        await Task.Yield();
        await Task.Yield();
        Assert.Equal(before, panel.Renders);
        Assert.Empty(probe.Observers);
    });

    [Fact]
    public Task A_callback_only_collector_combines_reads_and_loses_the_final_selection() => RunAsync(async (view, _) =>
    {
        var panel = view.Add<CallbackOnly>();
        var first = view.HoldNextDisplay();
        await panel.ShowAsync(42);
        var second = view.HoldNextDisplay();
        await panel.ShowAsync(43);
        first.SetResult();
        await UntilAsync(() => panel.History.Count == 1);
        second.SetResult();
        await UntilAsync(() => panel.History.Count == 2);
        Assert.Equal(new[] { 42, 43 }, panel.History[0]);
        Assert.Empty(panel.History[1]);
    });

    private static async Task RunAsync(Func<Display, Probe, Task> test, Action<BlazorQueriesOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddBlazorQueries(configure);
        services.AddProbe();
        await using var provider = services.BuildServiceProvider();
        await using var display = new Display(provider);
        await display.Dispatcher.InvokeAsync(() => test(display, provider.GetRequiredService<Probe>()))
            .WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static async Task UntilAsync(Func<bool> ready)
    {
        for (int i = 0; i < 1000 && !ready(); i++)
        {
            await Task.Yield();
        }

        Assert.True(ready());
    }

    private sealed class Panel : QueryComponentBase
    {
        [Inject] private IUserApi Api { get; set; } = null!;
        [Parameter] public int[] Ids { get; set; } = [];
        public int Renders { get; private set; }
        public string? Name { get; private set; }
        internal QueryResult<UserDto> Profile => UseQuery(UserQueries.ById(42), FetchAsync);
        private Task<UserDto> FetchAsync(int id, CancellationToken token) => Api.GetByIdAsync(id, token);

        public Task ShowAsync(params int[] ids) =>
            SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(Ids)] = ids }));

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            Renders++;
            Name = null;
            foreach (var id in Ids)
            {
                var result = id == 42 ? Profile : UseQuery(UserQueries.ById(id), Api.GetByIdAsync);
                Name = result.Data?.Name;
                builder.AddContent(0, Name);
            }
        }
    }

    private sealed class CallbackOnly : ComponentBase
    {
        private readonly HashSet<int> _reads = [];
        private int _selection;
        public List<int[]> History { get; } = [];

        public Task ShowAsync(int id)
        {
            _selection = id;
            return SetParametersAsync(ParameterView.Empty);
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder) => _reads.Add(_selection);

        protected override void OnAfterRender(bool firstRender)
        {
            History.Add([.. _reads]);
            _reads.Clear();
        }
    }

#pragma warning disable BL0006 // Only the test display controls when .NET 10 acknowledges a render batch.
    private sealed class Display(IServiceProvider provider, Action<Exception>? onError = null)
        : Renderer(provider, NullLoggerFactory.Instance)
    {
        public IQueryClient Client { get; } = provider.GetRequiredService<IQueryClient>();
        private readonly Dictionary<IComponent, int> _roots = [];
        private int[] _lastBatch = [];
        private TaskCompletionSource? _next;
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public TaskCompletionSource HoldNextDisplay() => _next = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public T Add<T>() where T : IComponent
        {
            var panel = (T)InstantiateComponent(typeof(T));
            _roots.Add(panel, AssignRootComponentId(panel));
            return panel;
        }

        public void Remove(IComponent panel)
        {
            RemoveRootComponent(_roots[panel]);
            _roots.Remove(panel);
        }

        public int UpdatesInLastBatch(IComponent panel) => _lastBatch.Count(id => id == _roots[panel]);

        protected override Task UpdateDisplayAsync(in RenderBatch batch)
        {
            _lastBatch = batch.UpdatedComponents.Array.Take(batch.UpdatedComponents.Count)
                .Select(diff => diff.ComponentId).ToArray();
            var held = _next;
            _next = null;
            return held?.Task ?? Task.CompletedTask;
        }

        protected override void HandleException(Exception exception)
        {
            if (onError is null)
            {
                throw exception;
            }

            onError(exception);
        }
    }
#pragma warning restore BL0006
}
