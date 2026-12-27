namespace FeralBool.BlazorQuery;

/// <summary>Identifies one query or a group of queries for invalidation.</summary>
public abstract class QueryTarget : IEquatable<QueryTarget>
{
    private protected QueryTarget(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>The case-sensitive name shared by a family of queries.</summary>
    public string Name { get; }

    /// <inheritdoc />
    public bool Equals(QueryTarget? other) =>
        ReferenceEquals(this, other) ||
        other is not null && GetType() == other.GetType() && Name == other.Name && SameArgument(other);

    private protected virtual bool SameArgument(QueryTarget other) => true;

    /// <inheritdoc />
    public sealed override bool Equals(object? obj) => Equals(obj as QueryTarget);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(GetType(), Name);

    /// <summary>Compares two targets by name, types and argument.</summary>
    public static bool operator ==(QueryTarget? left, QueryTarget? right) => Equals(left, right);

    /// <summary>Returns true when the targets differ.</summary>
    public static bool operator !=(QueryTarget? left, QueryTarget? right) => !Equals(left, right);
}
