namespace FeralBool.BlazorQuery;

/// <summary>Controls how a component displays and refreshes one query.</summary>
public sealed class QueryOptions
{
    /// <summary>How long a successful read remains fresh. Null uses the client default.</summary>
    public TimeSpan? StaleTime { get; init; }

    /// <summary>Display the previous page during a page change. Use one pager per keyed component.</summary>
    public bool KeepPreviousData { get; init; }
}
