![BlazorQueries](https://raw.githubusercontent.com/Boakade/BlazorQueries/main/docs/assets/blazorqueries.svg)

# BlazorQueries

Fetch, cache, and refresh data in .NET 10 Blazor. When a page and a sidebar ask for the same data at the same time, they share one request. Both update when the cached data changes.

[Installation](#installation) · [Quick start](https://github.com/Boakade/BlazorQueries/blob/main/docs/quick-start.md) · [Examples](#examples) · [API reference](https://github.com/Boakade/BlazorQueries/blob/main/docs/public-api.md) · [Run the sample](https://github.com/Boakade/BlazorQueries/tree/main/samples/Directory)

## Query and refresh

Create `Favorites.razor` with the [in-memory favorites service](https://github.com/Boakade/BlazorQueries/blob/main/docs/quick-start.md#add-the-favorites-service). Use the same key in components that share data.

```razor
@using BlazorQueries
@inherits QueryComponentBase
@inject FavoritesApi Api

@if (People.IsLoading) { <p>Loading…</p> }
@if (People.Data is { } users) { <p>Favorites (@users.Length)</p> }
@if (People.IsError) { <p>Could not load favorites.</p> }

<button disabled="@People.IsFetching" @onclick="People.RefetchAsync">
	Refresh
</button>

@code {
	private static readonly QueryKey<UserDto[]> Key = new("users.favorites");
	private QueryResult<UserDto[]> People =>
		UseQuery(Key, Api.GetFavoritesAsync);
}
```

## Mutation and invalidation

Append this to `Favorites.razor`. After a successful removal, `Invalidate(Key)` refreshes the count and the list. `field ??=` keeps the same mutation across renders.

```razor
@foreach (var user in People.Data ?? [])
{
	<button disabled="@Remove.IsPending" @onclick="() => RemoveAsync(user.Id)">
		Remove @user.Name
	</button>
}

@code {
	private MutationResult<int> Remove => field ??= UseMutation<int>(
		Api.RemoveFavoriteAsync, options => options.Invalidate(Key));

	private async Task RemoveAsync(int id)
	{
		if (!Remove.IsPending) await Remove.ExecuteAsync(id);
	}
}
```

## Work with the cache

Set [`StaleTime`](https://github.com/Boakade/BlazorQueries/blob/main/docs/important-defaults.md) above zero to reuse prefetched data without another request.

| Task | Call in the same component |
| --- | --- |
| Read without fetching | `QueryClient.GetData(Key)` |
| Fetch once without subscribing | `await QueryClient.FetchAsync(Key, Api.GetFavoritesAsync)` |
| Prefetch on hover | `await QueryClient.PrefetchAsync(Key, Api.GetFavoritesAsync)` |
| Refresh active queries after an external change | `await QueryClient.InvalidateAsync(Key)` |

## Examples

Each example runs on its own Razor page.

| Queries | Cache and refresh | User actions |
| --- | --- | --- |
| [Load a list](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#load-a-list) | [Read the cache](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#cache-only-read) | [Fetch on click](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#one-time-read) |
| [Change the query key](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#change-the-query-key) | [Check for a cached zero](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#check-for-a-cached-zero) | [Search on submit](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#search-on-submit) |
| [Run parallel queries](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#parallel-queries) | [Prefetch on hover](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#prefetch-on-intent) | [Keep rows visible while paging](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#paging) |
| [Wait for another query](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#dependent-queries) | [Refresh a result](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#refresh-a-result) | [Rename a user](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#rename-a-user) |
| [Retry a failed read](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#retry-a-failed-read) | [Refresh a group](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#refresh-a-group) | [Retry a failed removal](https://github.com/Boakade/BlazorQueries/blob/main/docs/blazor-examples.md#remove-a-favorite) |

## Installation

Run this in your .NET 10 Interactive Server or standalone WebAssembly app.

```sh
dotnet package add BlazorQueries --version 1.0.0 --project .
```

In `Program.cs`, put the `using` directive at the top and register services before `builder.Build()`. Include the last line only if you copied [`FavoritesApi.cs`](https://github.com/Boakade/BlazorQueries/blob/main/docs/quick-start.md#add-the-favorites-service).

```csharp
using BlazorQueries;

builder.Services.AddBlazorQueries();
builder.Services.AddScoped<FavoritesApi>();
```

[Upgrade from FeralBool.BlazorQuery](https://github.com/Boakade/BlazorQueries/blob/main/docs/v1.0.0-preview.md#upgrade-an-existing-app)

## About

BlazorQueries is an independent project inspired by [TanStack Query](https://tanstack.com/query). It is not affiliated with or endorsed by TanStack.

[Contributing](https://github.com/Boakade/BlazorQueries/blob/main/CONTRIBUTING.md) · [MIT license](https://github.com/Boakade/BlazorQueries/blob/main/LICENSE)
