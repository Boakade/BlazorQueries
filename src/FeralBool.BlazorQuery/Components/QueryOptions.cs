namespace FeralBool.BlazorQuery;

/// <summary>Controls how a component displays and refreshes one query.</summary>
public sealed class QueryOptions
{
    /// <summary>How long a successful read remains fresh. Null uses the query definition or client default.</summary>
    public TimeSpan? StaleTime { get; init; }

    /// <summary>Display the previous page during a page change. Use one pager per keyed component.</summary>
    public bool KeepPreviousData { get; init; }

    /// <summary>Creates a reusable query that uses the client freshness default.</summary>
    public static QueryOptions<T> Create<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch) =>
        new(key, fetch, null);

    /// <summary>Creates a reusable query with a freshness window. Zero makes cached data immediately stale.</summary>
    public static QueryOptions<T> Create<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
        TimeSpan staleTime) => new(key, fetch, staleTime);

    /// <summary>Creates a reusable query that passes the key's argument to every fetch attempt.</summary>
    public static QueryOptions<T> Create<TArg, T>(QueryKey<TArg, T> key, Func<TArg, CancellationToken, Task<T>> fetch)
        where TArg : notnull => CreateWithArgument(key, fetch, null);

    /// <summary>Creates a reusable query with a freshness window and passes the key's argument to each fetch attempt.</summary>
    public static QueryOptions<T> Create<TArg, T>(QueryKey<TArg, T> key, Func<TArg, CancellationToken, Task<T>> fetch,
        TimeSpan staleTime) where TArg : notnull => CreateWithArgument(key, fetch, staleTime);

    private static QueryOptions<T> CreateWithArgument<TArg, T>(QueryKey<TArg, T> key,
        Func<TArg, CancellationToken, Task<T>> fetch, TimeSpan? staleTime) where TArg : notnull
    {
        ArgumentNullException.ThrowIfNull(fetch);
        return new(key, ct => fetch(key.Argument, ct), staleTime);
    }
}

/// <summary>A typed query definition that can be shared by components and imperative reads.</summary>
/// <remarks>Keep the definition within the lifetime of any services captured by its fetch delegate.</remarks>
public sealed class QueryOptions<T>
{
    internal QueryOptions(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch, TimeSpan? staleTime)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(fetch);
        if (staleTime is { } window)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(window, TimeSpan.Zero, nameof(staleTime));
        }

        Key = key;
        Fetch = fetch;
        StaleTime = staleTime;
    }

    /// <summary>The key used to share cached data and pending fetches.</summary>
    public QueryKey<T> Key { get; }

    internal Func<CancellationToken, Task<T>> Fetch { get; }
    internal TimeSpan? StaleTime { get; }
}
