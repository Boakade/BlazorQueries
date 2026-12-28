# Quick start

Remove Ada from one favorites list and watch both lists update. The data lives in memory and resets on a full reload.

## Install BlazorQueries

Run this in a .NET 10 Interactive Server or standalone WebAssembly app.

```sh
dotnet package add BlazorQueries --version 1.0.0 --project .
```

## Query and remove favorites

Create `Favorites.razor` in your pages folder. The query and mutation share the same key.

```razor
@using BlazorQueries
@inherits QueryComponentBase
@inject FavoritesApi Api

@if (People.IsLoading) { <p>Loading…</p> }
@if (People.Data is { } users) { <p>Favorites (@users.Length)</p> }

@foreach (var user in People.Data ?? [])
{
	<button disabled="@Remove.IsPending" @onclick="() => RemoveAsync(user.Id)">
		Remove @user.Name
	</button>
}
<button disabled="@People.IsFetching" @onclick="People.RefetchAsync">Refresh</button>

@code {
	private static readonly QueryKey<UserDto[]> Key = new("users.favorites");

	private QueryResult<UserDto[]> People => UseQuery(Key, Api.GetFavoritesAsync);

	private MutationResult<int> Remove => field ??= UseMutation<int>(
		Api.RemoveFavoriteAsync, options => options.Invalidate(Key));

	private async Task RemoveAsync(int id)
	{
		if (!Remove.IsPending) await Remove.ExecuteAsync(id);
	}
}
```

## Add the favorites service

Create `FavoritesApi.cs` beside `Program.cs`.

```csharp
public sealed record UserDto(int Id, string Name);

public sealed class FavoritesApi
{
	private readonly List<UserDto> _users = [new(1, "Ada"), new(2, "Ben")];

	public async Task<UserDto[]> GetFavoritesAsync(CancellationToken ct)
	{
		await Task.Delay(250, ct);
		return _users.ToArray();
	}

	public Task RemoveFavoriteAsync(int id, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		_users.RemoveAll(user => user.Id == id);
		return Task.CompletedTask;
	}
}
```

In `Program.cs`, put the `using` directive at the top and both registrations before `builder.Build()`.

```csharp
using BlazorQueries;

builder.Services.AddBlazorQueries();
builder.Services.AddScoped<FavoritesApi>();
```

## Try it

Create `FavoritesPage.razor` beside `Favorites.razor`. If you enable Interactive Server per page, add `@rendermode InteractiveServer` below `@page`.

```razor
@page "/favorites"

<Favorites />
<Favorites />
```

1. Run `dotnet run` and open `/favorites`. Both lists show **Favorites (2)**.
2. Select **Remove Ada** in either list. Both show **Favorites (1)** with only Ben left.
3. Select **Refresh**. Ada stays removed. Reload the browser tab to start over.

After the removal succeeds, `Invalidate(Key)` refreshes both lists with one read.

[Handle a failed removal](blazor-examples.md#remove-a-favorite) · [Configure the cache](important-defaults.md)
