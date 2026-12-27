namespace FeralBool.BlazorQuery;

/// <summary>Configures the queries affected by a write.</summary>
public sealed class MutationOptions<TInput>
{
    private readonly HashSet<QueryTarget> _targets = [];

    private MutationOptions()
    {
    }

    /// <summary>Invalidate an exact key or all queries in a group. Overlapping targets refresh once.</summary>
    public MutationOptions<TInput> Invalidate(QueryTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        _targets.Add(target);
        return this;
    }

    internal static QueryTarget[] Configure(Action<MutationOptions<TInput>>? configure)
    {
        if (configure is null)
        {
            return [];
        }

        var options = new MutationOptions<TInput>();
        configure(options);
        var targets = options._targets;
        return [.. targets.Where(target => target is QueryGroup || !targets.Contains(new QueryGroup(target.Name)))];
    }
}
