using System.Diagnostics.CodeAnalysis;

namespace FeralBool.BlazorQuery;

/// <summary>Reads and updates the query cache for the current dependency injection scope.</summary>
public interface IQueryClient
{
    /// <summary>Returns fresh data or waits for a shared request. Cancellation stops only this caller's wait.</summary>
    Task<T> FetchAsync<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
        CancellationToken cancellationToken = default);

    /// <summary>Fetches using the key's argument for every attempt, including retries.</summary>
    Task<T> FetchAsync<TArg, T>(QueryKey<TArg, T> key, Func<TArg, CancellationToken, Task<T>> fetch,
        CancellationToken cancellationToken = default) where TArg : notnull;

    /// <summary>Warms the cache. Suppresses service failures and propagates caller cancellation.</summary>
    Task PrefetchAsync<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
        CancellationToken cancellationToken = default);

    /// <summary>Prefetches with the key's argument, suppresses service failures and propagates caller cancellation.</summary>
    Task PrefetchAsync<TArg, T>(QueryKey<TArg, T> key, Func<TArg, CancellationToken, Task<T>> fetch,
        CancellationToken cancellationToken = default) where TArg : notnull;

    /// <summary>Returns the last success, even when stale, or the default value on a miss. Never fetches.</summary>
    T? GetData<T>(QueryKey<T> key);

    /// <summary>Distinguishes a cached default value from a miss without extending retention.</summary>
    bool TryGetData<T>(QueryKey<T> key, [MaybeNullWhen(false)] out T value);

    /// <summary>Replaces the value for this key and supplies it to callers awaiting a superseded read.</summary>
    void SetData<T>(QueryKey<T> key, T value);

    /// <summary>Marks matching entries stale and awaits refreshes of observed entries.</summary>
    Task InvalidateAsync(QueryTarget target, CancellationToken cancellationToken = default);

    /// <summary>Clears this scope and cancels pending reads and writes. Late results cannot restore the old session.</summary>
    void Clear();
}
