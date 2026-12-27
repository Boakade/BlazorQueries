namespace FeralBool.BlazorQuery;

/// <summary>Configures the queries affected by a write.</summary>
public sealed class MutationOptions<TInput>
{
    private readonly HashSet<QueryTarget> _targets = [];
    private readonly List<Func<TInput, QueryTarget>> _selectors = [];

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

    /// <summary>Resolve an invalidation target from the submitted input before calling the service.</summary>
    public MutationOptions<TInput> InvalidateFor(Func<TInput, QueryTarget> selectTarget)
    {
        ArgumentNullException.ThrowIfNull(selectTarget);
        _selectors.Add(selectTarget);
        return this;
    }

    internal static Func<TInput, QueryTarget[]> Configure(Action<MutationOptions<TInput>>? configure)
    {
        if (configure is null)
        {
            return static _ => [];
        }

        var options = new MutationOptions<TInput>();
        configure(options);
        var fixedTargets = Normalize(options._targets);
        var selectors = options._selectors.ToArray();
        return selectors.Length == 0 ? _ => fixedTargets : SelectTargets;

        QueryTarget[] SelectTargets(TInput input)
        {
            var targets = new HashSet<QueryTarget>(fixedTargets);
            foreach (var selectTarget in selectors)
            {
                var target = selectTarget(input);
                ArgumentNullException.ThrowIfNull(target);
                targets.Add(target);
            }
            return Normalize(targets);
        }
    }

    private static QueryTarget[] Normalize(HashSet<QueryTarget> targets) =>
        [.. targets.Where(target => target is QueryGroup || !targets.Contains(new QueryGroup(target.Name)))];
}
