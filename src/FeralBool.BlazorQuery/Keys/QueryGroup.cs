namespace FeralBool.BlazorQuery;

/// <summary>Invalidates every query with the same ordinal name, across all types and arguments.</summary>
/// <param name="name">The query family name.</param>
public sealed class QueryGroup(string name) : QueryTarget(name);
