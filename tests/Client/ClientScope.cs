using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace FeralBool.BlazorQuery.Client.Tests;

internal sealed class ClientScope : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ClientScope(Action<BlazorQueryOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddBlazorQuery(configure);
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
