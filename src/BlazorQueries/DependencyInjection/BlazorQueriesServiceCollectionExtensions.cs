using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BlazorQueries;

/// <summary>Registers query services for a Blazor app.</summary>
public static class BlazorQueriesServiceCollectionExtensions
{
    /// <summary>Registers one cache per scope. Supply configuration at most once.</summary>
    public static IServiceCollection AddBlazorQueries(
        this IServiceCollection services, Action<BlazorQueriesOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var existing = services.FirstOrDefault(d => d.ServiceType == typeof(QuerySettings));
        if (existing is not null)
        {
            if (configure is null)
            {
                return services;
            }

            if (existing.ImplementationInstance is QuerySettings { Configured: true })
            {
                throw new InvalidOperationException("Blazor Query has already been configured.");
            }
        }

        var options = new BlazorQueriesOptions();
        configure?.Invoke(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.StaleTime, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.GcTime, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(options.RetryCount);

        var settings = new QuerySettings(options.StaleTime, options.GcTime, options.RetryCount, configure != null);
        services.Replace(ServiceDescriptor.Singleton(settings));
        services.TryAddScoped<IQueryClient>(sp => new QueryClient(
            sp.GetRequiredService<QuerySettings>(), sp.GetService<TimeProvider>() ?? TimeProvider.System));
        return services;
    }
}

internal sealed record QuerySettings(TimeSpan StaleTime, TimeSpan GcTime, int RetryCount, bool Configured);
