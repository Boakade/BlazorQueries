namespace FeralBool.BlazorQuery;

/// <summary>Fetches and prefetches reusable query definitions.</summary>
public static class QueryClientExtensions
{
    /// <summary>Returns cached data within the selected freshness window or awaits a shared fetch.</summary>
    /// <param name="client">The scoped client.</param>
    /// <param name="query">The key, fetch delegate and default freshness window.</param>
    /// <param name="staleTime">The freshness override. Null uses the definition or client default. Zero treats cached data as stale.</param>
    /// <param name="cancellationToken">Cancels only this caller's wait.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="staleTime"/> is negative.</exception>
    /// <exception cref="NotSupportedException">A freshness window was supplied to a custom client.</exception>
    public static Task<T> FetchAsync<T>(this IQueryClient client, QueryOptions<T> query, TimeSpan? staleTime = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(query);
        return (staleTime ?? query.StaleTime) is { } freshness
            ? GetClient(client, freshness).FetchCoreAsync(query.Key, query.Fetch, freshness, prefetch: false,
                cancellationToken)
            : client.FetchAsync(query.Key, query.Fetch, cancellationToken);
    }

    /// <summary>Warms the cache for the query. Suppresses service failures and propagates caller cancellation.</summary>
    /// <param name="client">The scoped client.</param>
    /// <param name="query">The key, fetch delegate and default freshness window.</param>
    /// <param name="staleTime">The freshness override. Null uses the definition or client default. Zero treats cached data as stale.</param>
    /// <param name="cancellationToken">Cancels only this caller's wait.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="staleTime"/> is negative.</exception>
    /// <exception cref="NotSupportedException">A freshness window was supplied to a custom client.</exception>
    public static Task PrefetchAsync<T>(this IQueryClient client, QueryOptions<T> query, TimeSpan? staleTime = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(query);
        return (staleTime ?? query.StaleTime) is { } freshness
            ? GetClient(client, freshness).FetchCoreAsync(query.Key, query.Fetch, freshness, prefetch: true,
                cancellationToken)
            : client.PrefetchAsync(query.Key, query.Fetch, cancellationToken);
    }

    private static QueryClient GetClient(IQueryClient client, TimeSpan staleTime)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(staleTime, TimeSpan.Zero);
        return client as QueryClient
            ?? throw new NotSupportedException("Query freshness requires the client registered by AddBlazorQuery.");
    }
}
