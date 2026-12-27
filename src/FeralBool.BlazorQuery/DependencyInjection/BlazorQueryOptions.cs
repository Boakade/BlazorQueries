namespace FeralBool.BlazorQuery;

/// <summary>Default policies copied when the query client is registered.</summary>
public sealed class BlazorQueryOptions
{
    /// <summary>How long a success stays fresh. Zero permits a refresh on every new read.</summary>
    public TimeSpan StaleTime { get; set; }

    /// <summary>How long to keep unused entries. Defaults to five minutes.</summary>
    public TimeSpan GcTime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Additional attempts after a failed read. Defaults to zero.</summary>
    public int RetryCount { get; set; }
}
