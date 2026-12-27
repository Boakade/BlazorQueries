using Microsoft.Extensions.DependencyInjection;

namespace BlazorQueries.Client.Tests;

public class RegistrationTests
{
    [Fact]
    public async Task Registration_is_scoped_idempotent_and_copies_configuration()
    {
        var services = new ServiceCollection();
        BlazorQueriesOptions? saved = null;
        Assert.Same(services, services.AddBlazorQueries());
        services.AddBlazorQueries(options =>
        {
            options.StaleTime = TimeSpan.FromDays(1);
            saved = options;
        });
        saved!.StaleTime = TimeSpan.Zero;
        services.AddBlazorQueries();
        Assert.Throws<InvalidOperationException>(() => services.AddBlazorQueries(_ => { }));
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var client = Assert.Single(first.ServiceProvider.GetServices<IQueryClient>());
        Assert.Same(client, first.ServiceProvider.GetRequiredService<IQueryClient>());
        var other = second.ServiceProvider.GetRequiredService<IQueryClient>();
        var key = new QueryKey<string>("user");
        client.SetData(key, "Ada");
        Assert.Equal("Ada", await client.FetchAsync(key, _ => Task.FromResult("changed")));
        Assert.Null(other.GetData(key));
    }

    [Fact]
    public void Rejects_negative_options_at_registration()
    {
        var services = new ServiceCollection();
        var negative = TimeSpan.FromTicks(-1);
        Assert.Throws<ArgumentOutOfRangeException>(() => services.AddBlazorQueries(o => o.GcTime = negative));
        Assert.Throws<ArgumentOutOfRangeException>(() => services.AddBlazorQueries(o => o.StaleTime = negative));
        Assert.Throws<ArgumentOutOfRangeException>(() => services.AddBlazorQueries(o => o.RetryCount = -1));
        Assert.Empty(services);
    }

    [Fact]
    public async Task Null_inputs_are_rejected_before_reading_the_cache()
    {
        using var scope = new ClientScope();
        IQueryClient client = scope.Client;
        var key = new QueryKey<int, int>("id", 42);
        client.SetData(key, 1);
        Assert.Throws<ArgumentNullException>(() => client.GetData<int>(null!));
        Assert.Throws<ArgumentNullException>(() => client.TryGetData<int>(null!, out _));
        Assert.Throws<ArgumentNullException>(() => client.SetData(null!, 1));
        await Assert.ThrowsAsync<ArgumentNullException>(() => client.InvalidateAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => client.FetchAsync<int>(key, null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => client.PrefetchAsync<int, int>(key, null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => client.FetchAsync<int>(null!, _ => Task.FromResult(1)));
    }
}
