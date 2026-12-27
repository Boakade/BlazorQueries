using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace FeralBool.BlazorQuery.Mutations.Tests;

internal sealed class Form : QueryComponentBase
{
    public MutationResult<int, string> Rename(Func<int, CancellationToken, Task<string>> execute,
        Action<MutationOptions<int>>? configure = null) => UseMutation<int, string>(execute, configure);

    public MutationResult<int, string> RenameAndStore(Func<int, CancellationToken, Task<string>> execute,
        Func<int, QueryKey<string>> resultKey, Action<MutationOptions<int>>? configure = null) =>
        UseMutationWithCacheUpdate(execute, resultKey, configure);

    public MutationResult<int> Remove(Func<int, CancellationToken, Task> execute,
        Action<MutationOptions<int>>? configure = null) => UseMutation<int>(execute, configure);
}

internal sealed class Viewer : QueryComponentBase
{
    [Parameter] public QueryKey<string> Key { get; set; } = null!;
    [Parameter] public Func<CancellationToken, Task<string>> Fetch { get; set; } = null!;
    public QueryResult<string> Result { get; private set; } = null!;

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        Result = UseQuery(Key, Fetch);
        builder.AddContent(0, Result.Data);
    }
}

#pragma warning disable BL0006 // A test renderer drives interactive attachment and removal on .NET 10.
internal sealed class MutationHost(IServiceProvider services) : Renderer(services, NullLoggerFactory.Instance)
{
    private readonly Dictionary<IComponent, int> _ids = [];
    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
    public IQueryClient Client { get; } = services.GetRequiredService<IQueryClient>();

    public static async Task RunAsync(Func<MutationHost, Form, Task> scenario, int retries = 0,
        TimeSpan? gcTime = null)
    {
        var services = new ServiceCollection();
        services.AddBlazorQuery(options =>
        {
            options.StaleTime = TimeSpan.FromHours(1);
            options.RetryCount = retries;
            options.GcTime = gcTime ?? options.GcTime;
        });
        await using var provider = services.BuildServiceProvider();
        await using var host = new MutationHost(provider);
        await host.Dispatcher.InvokeAsync(() => scenario(host, host.Add<Form>()))
            .WaitAsync(TimeSpan.FromSeconds(10));
    }

    public async Task<Viewer> WatchAsync(QueryKey<string> key, Func<CancellationToken, Task<string>> fetch)
    {
        var viewer = Add<Viewer>();
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(Viewer.Key)] = key,
            [nameof(Viewer.Fetch)] = fetch
        });
        await RenderRootComponentAsync(_ids[viewer], parameters);
        return viewer;
    }

    private T Add<T>() where T : IComponent
    {
        var component = (T)InstantiateComponent(typeof(T));
        _ids.Add(component, AssignRootComponentId(component));
        return component;
    }

    public void Remove(Form form) => RemoveRootComponent(_ids[form]);

    protected override Task UpdateDisplayAsync(in RenderBatch batch) => Task.CompletedTask;
    protected override void HandleException(Exception exception) => throw exception;
}
#pragma warning restore BL0006
