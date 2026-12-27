using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace BlazorQueries.Client.Tests;

internal sealed class ClientScope : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ClientScope(Action<BlazorQueriesOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddBlazorQueries(configure);
        _provider = services.BuildServiceProvider(validateScopes: true);
        _scope = _provider.CreateScope();
        Client = (QueryClient)_scope.ServiceProvider.GetRequiredService<IQueryClient>();
    }

    public FakeTimeProvider Clock { get; } = new();
    public QueryClient Client { get; }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
    }
}

internal static class ObservationExtensions
{
    internal static QueryClient.QueryObserver<T> Observe<T>(this QueryClient client, QueryKey<T> key,
        Func<CancellationToken, Task<T>> queryFn, Action changed, QuerySnapshot<T> rendered,
        TimeSpan? staleTime = null)
    {
        client.Observe(key, queryFn, changed, rendered, out var observer, staleTime);
        return observer;
    }
}
