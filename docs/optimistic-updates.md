# Optimistic updates after 1.0

Design note only. The [1.0 proposal](v1.0.md) waits for successful writes before invalidating data. This earlier sketch preserves the use case for a later release. It assumes the [directory app](blazor-examples.md#shared-application-types).

Before adding this API, specify how to preserve a second successful removal when the first fails, how to handle a read that already includes one write, and how an explicit `SetData` interacts with a pending update. Replaying a non-idempotent operation such as an increment twice would corrupt the display.

## Candidate API

The candidate adds a chainable method to `MutationOptions<TInput>`. The handle's input type determines the updater's second argument.

```csharp
MutationOptions<TInput> OptimisticUpdate<T>(QueryKey<T> key, Func<T, TInput, T> update)
```

1. Apply the pure updater immediately if the target already has a value. Return a replacement value. Never mutate the cached object in place.
2. Execute the write once. Keep `IsPending` true through any configured refreshes.
3. On success, retain the local change until authoritative data arrives. If the server returns the complete object, the caller can also use `SetData` on the detail query.
4. On failure or cancellation, remove only this execution's optimistic change. Keep newer writes and other pending changes. Reapply pending updates in submission order when the underlying value changes.
5. Invalidate declared targets after success. Also reconcile optimistically changed targets after failure or cancellation unless the client was cleared. Merge overlapping targets into one refresh per active key. A refresh error does not turn a successful save into a failed save.

## Optimistic favorites

`Favorites.razor` removes the row immediately. A server rejection restores the row. The updater returns a new array so observers never see a partially edited collection.

```razor
@page "/favorites"
@inject IUserApi Api

@{
    var favorites = UseQuery(UserQueries.Favorites, Api.GetFavoritesAsync);
}

<h1>Favorites</h1>
@if (favorites.IsLoading)
{
    <p>Loading favorites…</p>
}
@if (favorites.TryGetData(out var rows))
{
    @if (rows.Length == 0)
    {
        <p>No favorites.</p>
    }
    @foreach (var person in rows)
    {
        <p @key="person.Id">
            @person.Name
            <button disabled="@Remove.IsPending"
                    @onclick="() => RemoveAsync(person.Id)">Remove</button>
        </p>
    }
}
@if (favorites.IsError)
{
    <button @onclick="favorites.RefetchAsync">Retry favorites</button>
}
@if (Remove.IsError)
{
    <p role="alert">@_failure</p>
}

@code {
    private string? _failure;
    private MutationResult<int> Remove
    {
        get => field ??= UseMutation<int>(Api.RemoveFavoriteAsync, options => options
            .OptimisticUpdate(UserQueries.Favorites,
                (rows, id) => rows.Where(row => row.Id != id).ToArray())
            .Invalidate(UserQueries.Favorites));
    }

    private async Task RemoveAsync(int id)
    {
        if (Remove.IsPending) return;

        try
        {
            await Remove.ExecuteAsync(id);
        }
        catch (HttpRequestException)
        {
            _failure = "Could not remove the favorite.";
        }
    }
}
```

One mutation handle allows one pending operation. Use a keyed child component with its own handle per row if independent rows should save concurrently. A failed removal must never restore another user's successfully removed favorite.
