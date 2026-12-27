namespace FeralBool.BlazorQuery;

internal readonly record struct QuerySnapshot<T>(
    T? Data, DateTimeOffset? UpdatedAt, Exception? Error, bool IsFetching, bool IsStale, long Session, long Revision)
{
    internal bool HasData => UpdatedAt.HasValue;
}
