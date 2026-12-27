namespace FeralBool.BlazorQuery;

/// <summary>Identifies a cached value of type <typeparamref name="T"/>.</summary>
/// <remarks>Use the supplied key types directly. Custom subclasses are unsupported.</remarks>
/// <param name="name">The query family name.</param>
public class QueryKey<T>(string name) : QueryTarget(name);

/// <summary>Identifies a typed query with an immutable argument.</summary>
public sealed class QueryKey<TArg, T> : QueryKey<T> where TArg : notnull
{
    /// <summary>Creates a key using the default equality comparer for the argument type.</summary>
    public QueryKey(string name, TArg argument) : base(name)
    {
        ArgumentNullException.ThrowIfNull(argument);
        Argument = argument;
    }

    /// <summary>The argument supplied to each fetch attempt.</summary>
    public TArg Argument { get; }

    private protected override bool SameArgument(QueryTarget other) =>
        EqualityComparer<TArg>.Default.Equals(Argument, ((QueryKey<TArg, T>)other).Argument);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Argument);
}
