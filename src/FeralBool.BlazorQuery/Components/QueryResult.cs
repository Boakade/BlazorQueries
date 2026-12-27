using System.Diagnostics.CodeAnalysis;

namespace FeralBool.BlazorQuery;

/// <summary>A snapshot of one query as displayed by a component.</summary>
public sealed class QueryResult<T>
{
    private readonly Func<Task> _refetch;

    internal QueryResult(QuerySnapshot<T> snapshot, bool scheduled, QueryResult<T>? previous, Func<Task> refetch)
    {
        _refetch = refetch;
        IsFetching = scheduled || snapshot.IsFetching;
        IsStale = snapshot.IsStale;
        UpdatedAt = snapshot.UpdatedAt;
        Error = scheduled && !snapshot.HasData ? null : snapshot.Error;
        IsPlaceholderData = IsFetching && !snapshot.HasData && Error is null && previous is { HasData: true };
        HasData = snapshot.HasData || IsPlaceholderData;
        Data = IsPlaceholderData ? previous!.Data : snapshot.Data;
    }

    /// <summary>The displayed value, including previous rows while paging.</summary>
    public T? Data { get; }

    /// <summary>True for a cached value or placeholder, including a successful null or default.</summary>
    public bool HasData { get; }

    /// <summary>Returns the displayed value if available.</summary>
    public bool TryGetData([MaybeNullWhen(false)] out T value)
    {
        value = Data!;
        return HasData;
    }

    /// <summary>The most recent terminal error for this key.</summary>
    public Exception? Error { get; }

    /// <summary>A failed refresh sets this flag even when the last successful data is still available.</summary>
    public bool IsError => Error != null;

    /// <summary>Whether a read is scheduled, running or waiting for a retry.</summary>
    public bool IsFetching { get; }

    /// <summary>Whether a read is pending without displayable data.</summary>
    public bool IsLoading => IsFetching && !HasData;

    /// <summary>Whether the selected value needs refreshing under this observer's policy.</summary>
    public bool IsStale { get; }

    /// <summary>Whether the displayed data belongs to the previous argument.</summary>
    public bool IsPlaceholderData { get; }

    /// <summary>Time of the last successful fetch or cache update for this key, if any.</summary>
    public DateTimeOffset? UpdatedAt { get; }

    /// <summary>Refresh this key while it remains attached. Read failures appear on the next result.</summary>
    public Task RefetchAsync() => _refetch();
}
