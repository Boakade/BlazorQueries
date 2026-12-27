# Build a user directory in Blazor

Open a profile before its request finishes, change the page of a search, or save a name while another view still shows the old one. The [directory sample](../samples/Directory/README.md#try-the-directory) lets you pause requests and see which queries refresh.

New to `UseQuery`? Start with [your first query](quick-start.md) and [the cache defaults](important-defaults.md).

These recipes use the same [models, keys, and service](#shared-application-types). Copy the components you need into `Components/Pages` unless a recipe specifies another folder.

| Task | What to use |
| --- | --- |
| [Show a list](#directory) or [follow a route parameter](#user-details) | A query property in `@code` or a partial class |
| [Show a cached name or unread count](#cache-only-read) | `GetData` or `TryGetData` |
| [Read once on a click](#one-time-read) | `FetchAsync` |
| [Load a profile before navigation](#prefetch-on-intent) | `PrefetchAsync` |
| [Wait for a team ID](#account-overview) | A query inside an `@if` block |
| [Keep rows visible between pages](#search-and-paging) | `KeepPreviousData` |
| [Rename a user](#rename-a-user) or [remove a favorite](#remove-a-favorite) | `UseMutation` |
| [Refresh all searches](#refresh-from-an-existing-component) | `IQueryClient.InvalidateAsync` |

## Directory

Create `DirectoryPage.razor`. Read the `People` property in the markup so the component subscribes to the list. Check `IsError` separately so users can still follow the links after a failed refresh.

```razor
@page "/users"
@inject IUserApi Api

<h1>Directory</h1>

@if (People.IsLoading)
{
	<p role="status">Loading users…</p>
}
@if (People.HasData)
{
	var rows = People.Data ?? [];
	@if (rows.Length == 0)
	{
		<p>No users yet.</p>
	}
	<ul>
		@foreach (var person in rows)
		{
			<li @key="person.Id">
				<a href="@($"/users/{person.Id}")">@person.Name</a>
			</li>
		}
	</ul>
}
@if (People.IsError)
{
	<p role="alert">Could not load the latest directory.</p>
	<button @onclick="People.RefetchAsync">Retry</button>
}

@code
{
	private QueryResult<UserDto[]> People =>
		UseQuery(UserQueries.All, Api.GetAllAsync);
}
```

Open `/users`. An empty array shows **No users yet.** A failed request shows **Retry**.

## User details

Create `UserDetails.razor.cs` in the same folder as `UserDetails.razor`. Match the namespace to your app. The partial class shares the injected `Api` property with the markup.

```csharp
using BlazorQueries;
using Microsoft.AspNetCore.Components;

namespace DirectoryApp.Components.Pages;

public partial class UserDetails
{
	[Parameter] public int Id { get; set; }

	private QueryResult<UserDto> Profile =>
		UseQuery(UserQueries.Profile(Id, Api));
}
```

Read `Profile` on each render. The getter uses the current `Id`. Storing the first result in a field would keep the first user's key.

In `UserDetails.razor`, use `Profile.Data is { } person` to give the non-null profile a local name. Include the [rename form](#rename-a-user) if you want to edit the profile. Otherwise omit the `RenameUser` line.

```razor
@page "/users/{Id:int}"
@inject IUserApi Api

@if (Profile.IsLoading)
{
	<p role="status">Loading profile…</p>
}
@if (Profile.Data is { } person)
{
	<h1>@person.Name</h1>
	<RenameUser @key="person.Id" Id="person.Id" CurrentName="@person.Name" />
	@if (Profile.IsFetching)
	{
		<span role="status">Refreshing profile…</span>
	}
}
@if (Profile.IsError)
{
	<p role="alert">@(Profile.HasData
		? "Refresh failed. Showing the last loaded profile."
		: "Could not load this profile.")</p>
}
<button disabled="@Profile.IsFetching" @onclick="Profile.RefetchAsync">
	@(Profile.IsError ? "Retry" : "Refresh")
</button>
```

Navigate from `/users/42` to `/users/43` before the first request finishes. A late response for 42 cannot replace 43. The form's `@key` preserves drafts on refresh and gives each person a separate form.

## Cache-only read

Use `RecentUserLink.razor` to show a name from a previous visit. Fall back to the ID when the cache has no profile.

```razor
<a href="@($"/users/{Id}")">@(CachedUser?.Name ?? $"User {Id}")</a>

@code
{
	[Parameter, EditorRequired] public int Id { get; set; }

	private UserDto? CachedUser => QueryClient.GetData(UserQueries.ById(Id));
}
```

The lookup accepts stale data. It sends no request and creates no subscription. The link picks up a new name the next time Blazor renders it.

In `UnreadBadge.razor`, use the [client form of TryGetData](public-api.md#trygetdata) to distinguish zero unread messages from a missing count.

```razor
@if (QueryClient.TryGetData(UserQueries.UnreadCount, out var count))
{
	<span>Unread messages: @count</span>
}
else
{
	<span>Unread count unavailable</span>
}
```

## One-time read

Create `UnreadSnapshot.razor` to check the inbox on demand. `FetchAsync` reuses a fresh count or waits for a request. Later cache changes leave the displayed message alone. For a count that follows the cache, use the [account overview](#account-overview).

```razor
@inject IUserApi Api

<button @onclick="CountAsync">Check unread messages</button>
<span role="status">@_message</span>

@code
{
	private string _message = "";

	private async Task CountAsync()
	{
		try
		{
			var count = await QueryClient.FetchAsync(UserQueries.UnreadCount, Api.GetUnreadCountAsync);
			_message = $"Unread messages: {count}";
		}
		catch (OperationCanceledException)
		{
			_message = "";
		}
		catch (HttpRequestException)
		{
			_message = "Could not read the count. Try again.";
		}
	}
}
```

## Prefetch on intent

Create `UserLink.razor` to start a profile request when a user points at a link or moves keyboard focus to it. The link and [profile page](#user-details) share the [profile definition](#give-each-read-a-key). It holds the key, the service method, and a one-minute freshness window.

```razor
@inject IUserApi Api

<a href="@($"/users/{Id}")"
   @onpointerenter="WarmAsync"
   @onfocus="WarmAsync">@Name</a>

@code
{
	[Parameter, EditorRequired] public int Id { get; set; }
	[Parameter, EditorRequired] public string Name { get; set; } = "";

	private Task WarmAsync() =>
		QueryClient.PrefetchAsync(UserQueries.Profile(Id, Api));
}
```

In the directory loop, replace the anchor with the `UserLink` component shown in [the search results](#search-and-paging). Navigation can join a pending request or reuse a fresh profile. A failed prefetch leaves the link usable.

For a one-time read, call `await QueryClient.FetchAsync(UserQueries.Profile(Id, Api))`. Add `staleTime: TimeSpan.Zero` to fetch again even within the minute. The override affects only this call. A pending request for the same key still serves both callers.

## Account overview

Pass the selected user's ID to `AccountOverview.razor` as `UserId`. Load the profile and unread count independently. Call `GetTeam` inside the profile branch so the team query runs only when a team ID exists.

```razor
@inject IUserApi Api

@if (Unread.HasData)
{
	<p>Unread messages: @Unread.Data</p>
}
else if (Unread.IsLoading)
{
	<p>Checking messages…</p>
}
@if (Unread.IsError)
{
	<button @onclick="Unread.RefetchAsync">Retry unread count</button>
}

@if (Profile.Data is { } person)
{
	var teamQuery = GetTeam(person.TeamId);
	<h2>@person.Name</h2>
	@if (teamQuery.Data is { } team)
	{
		<p>Team: @team.Name</p>
	}
	else if (teamQuery.IsLoading)
	{
		<p>Loading team…</p>
	}
	@if (teamQuery.IsError)
	{
		<button @onclick="teamQuery.RefetchAsync">Retry team</button>
	}
}
else if (Profile.IsLoading)
{
	<p>Loading profile…</p>
}
@if (Profile.IsError)
{
	<button @onclick="Profile.RefetchAsync">Retry profile</button>
}

@code
{
	[Parameter] public int UserId { get; set; }

	private QueryResult<UserDto> Profile =>
		UseQuery(UserQueries.ById(UserId), Api.GetByIdAsync);

	private QueryResult<int> Unread =>
		UseQuery(UserQueries.UnreadCount, Api.GetUnreadCountAsync,
			new QueryOptions { StaleTime = TimeSpan.FromSeconds(15) });

	private QueryResult<TeamDto> GetTeam(int teamId) =>
		UseQuery(UserQueries.Team(teamId), Api.GetTeamAsync);
}
```

A failed team request leaves the other panels usable. A profile change can select another team without a separate event handler.

## Search and paging

In `UserSearch.razor`, keep the draft separate from the submitted term. Key the results component by the submitted term. Each new search starts on page 1 without rows from the previous search.

This example has one directory. If users can switch tenants or accounts, include those IDs in both `UserFilter` and the component key, for example `@key="(TenantId, UserId, _term)"`. Changing only the query key can leave the previous account's rows on screen while the next request runs. [Clear the session](public-api.md#session-changes) on logout.

```razor
@page "/users/search"

<form @onsubmit="Apply" @onsubmit:preventDefault>
	<label>Find users <input @bind="_draft" @bind:event="oninput" /></label>
	<button type="submit">Search</button>
</form>

<UserResults @key="_term" Term="@_term" />

@code
{
	private string _draft = "";
	private string _term = "";

	private void Apply() => _term = _draft.Trim();
}
```

Create `UserResults.razor` and [UserLink.razor](#prefetch-on-intent). Include both the term and the page number in the query key. Set `KeepPreviousData` on the results query to keep rows visible while the next page loads.

```razor
@inject IUserApi Api

@if (Results.IsLoading)
{
	<p role="status">Loading page @_page…</p>
}
@if (Results.Data is { } page)
{
	@if (Results.IsPlaceholderData)
	{
		<p role="status">Showing previous results while page @_page loads…</p>
	}
	else
	{
		<p>Page @_page</p>
	}
	@if (page.Items.Length == 0)
	{
		<p>No matches.</p>
	}
	@foreach (var person in page.Items)
	{
		<p @key="person.Id"><UserLink Id="person.Id" Name="@person.Name" /></p>
	}
	<button disabled="@(!page.HasNext || Results.IsPlaceholderData)"
			@onclick="() => GoTo(_page + 1)">Next</button>
}
@if (Results.IsError)
{
	<p role="alert">Could not load page @_page.</p>
	<button @onclick="Results.RefetchAsync">Retry</button>
}
<button disabled="@(_page == 1 || Results.IsPlaceholderData)"
		@onclick="() => GoTo(_page - 1)">Previous</button>

@code
{
	[Parameter, EditorRequired] public string Term { get; set; } = "";

	private int _page = 1;

	private QueryResult<UserPage> Results => UseQuery(
		UserQueries.Search(new UserFilter(Term, _page)),
		Api.SearchAsync,
		new QueryOptions { KeepPreviousData = true });

	private void GoTo(int page) => _page = page;
}
```

Disable **Next** while the previous rows are visible. Their `HasNext` value describes the old page. If a new page fails, **Retry** requests that page again. **Previous** takes you back.

## Rename a user

Create `RenameUser.razor` for the [profile page](#user-details). Keep one mutation handle for the lifetime of the form. The C# 14 `field` keyword lets the getter create the handle on first use.

The server returns the complete profile. Store it under the ID from the submitted request. Invalidate each list that can show the old name. The `Searches` group covers all terms and pages.

```razor
@inject IUserApi Api

<form @onsubmit="SaveAsync" @onsubmit:preventDefault>
	<label>Name <input required @bind="Name" @bind:event="oninput"
					   disabled="@Save.IsPending" /></label>
	<button type="submit" disabled="@(!CanSave)">
		@(Save.IsPending ? "Saving…" : "Save")
	</button>
</form>
@if (_message is not null)
{
	<p role="status">@_message</p>
}

@code
{
	[Parameter, EditorRequired] public int Id { get; set; }
	[Parameter, EditorRequired] public string CurrentName { get; set; } = "";

	private string? _draft;
	private string? _message;

	private string Name
	{
		get => _draft ?? CurrentName;
		set => _draft = value;
	}

	private bool CanSave => !Save.IsPending && !string.IsNullOrWhiteSpace(_draft) && _draft.Trim() != CurrentName;

	private MutationResult<RenameRequest, UserDto> Save
	{
		get => field ??= UseMutationWithCacheUpdate<RenameRequest, UserDto>(
			Api.RenameAsync, request => UserQueries.ById(request.Id), options => options
				.Invalidate(UserQueries.All)
				.Invalidate(UserQueries.Searches)
				.Invalidate(UserQueries.Favorites));
	}

	private async Task SaveAsync()
	{
		if (!CanSave)
		{
			return;
		}

		_message = null;
		try
		{
			var saved = await Save.ExecuteAsync(new RenameRequest(Id, Name.Trim()));
			_draft = null;
			_message = $"Saved as {saved.Name}.";
		}
		catch (OperationCanceledException)
		{
			_message = "Stopped waiting. Check the profile before saving again.";
		}
		catch (HttpRequestException)
		{
			_message = "Save failed. Your edit is still here.";
		}
	}
}
```

**Save** stays disabled through the write and active refreshes. A failed write preserves the draft. On success, the form and heading show the returned name without another profile read. A list refresh failure leaves the saved profile visible.

If the service returns only a confirmation, use `UseMutation` with `options.InvalidateFor(request => UserQueries.ById(request.Id))`. This reloads the submitted profile if it is still active.

## Remove a favorite

Use `MutationResult<int>` in `Favorites.razor` for a service that accepts a user ID and returns a `Task` without a value. Keep the row visible until the refreshed list arrives.

```razor
@page "/favorites"
@inject IUserApi Api

<h1>Favorites</h1>
@if (FavoriteUsers.IsLoading)
{
	<p>Loading favorites…</p>
}
@if (FavoriteUsers.Data is { } rows)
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
@if (FavoriteUsers.IsError)
{
	<button @onclick="FavoriteUsers.RefetchAsync">Retry favorites</button>
}
@if (_error is not null)
{
	<p role="alert">@_error</p>
}

@code
{
	private string? _error;

	private QueryResult<UserDto[]> FavoriteUsers =>
		UseQuery(UserQueries.Favorites, Api.GetFavoritesAsync);

	private MutationResult<int> Remove
	{
		get => field ??= UseMutation<int>(Api.RemoveFavoriteAsync, options => options
			.Invalidate(UserQueries.Favorites));
	}

	private async Task RemoveAsync(int id)
	{
		if (Remove.IsPending)
		{
			return;
		}

		_error = null;
		try
		{
			await Remove.ExecuteAsync(id);
		}
		catch (OperationCanceledException)
		{
			_error = "Stopped waiting. Check your favorites before trying again.";
		}
		catch (HttpRequestException)
		{
			_error = "Could not remove the favorite.";
		}
	}
}
```

One handle allows one pending removal. To remove several favorites independently, give each row a keyed child component with its own handle.

## Refresh from an existing component

Place `DirectoryToolbar.razor` outside the folder that inherits `QueryComponentBase`. Inject `IQueryClient` to keep your existing base class.

```razor
@using DirectoryApp
@using BlazorQueries
@inject IQueryClient Client

<button @onclick="RefreshAsync">Refresh search results</button>

@code
{
	private Task RefreshAsync() => Client.InvalidateAsync(UserQueries.Searches);
}
```

The client refreshes searches that components currently display. Other cached searches become stale. To target a single page, pass its exact search key instead of the group.

## Shared application types

These examples assume an interactive .NET 10 app named `DirectoryApp`, implicit .NET usings, and the standard Blazor imports for components and events. Replace the example namespaces with your own.

### Define the service contract

Put these types in `Models.cs`. Supply and register your own `IUserApi` implementation. Return empty arrays for empty lists. The handlers expect `HttpRequestException` for transport errors and unsuccessful HTTP responses.

```csharp
namespace DirectoryApp;

public sealed record UserDto(int Id, string Name, int TeamId);
public sealed record TeamDto(int Id, string Name);
public sealed record UserFilter(string Term, int Page);
public sealed record UserPage(UserDto[] Items, bool HasNext);
public sealed record RenameRequest(int Id, string Name);

public interface IUserApi
{
	Task<UserDto[]> GetAllAsync(CancellationToken ct);
	Task<UserDto> GetByIdAsync(int id, CancellationToken ct);
	Task<UserPage> SearchAsync(UserFilter filter, CancellationToken ct);
	Task<TeamDto> GetTeamAsync(int teamId, CancellationToken ct);
	Task<int> GetUnreadCountAsync(CancellationToken ct);
	Task<UserDto[]> GetFavoritesAsync(CancellationToken ct);
	Task<UserDto> RenameAsync(RenameRequest request, CancellationToken ct);
	Task RemoveFavoriteAsync(int id, CancellationToken ct);
}
```

### Give each read a key

In `UserQueries.cs`, reuse the same keys for reads, writes, and invalidation. Use an immutable record for a search so equal terms and page numbers select the same entry.

```csharp
using BlazorQueries;

namespace DirectoryApp;

public static class UserQueries
{
	public static QueryKey<UserDto[]> All { get; } = new("users.all");
	public static QueryKey<int, UserDto> ById(int id) => new("users.by-id", id);
	public static QueryOptions<UserDto> Profile(int id, IUserApi api) =>
		QueryOptions.Create(ById(id), api.GetByIdAsync, TimeSpan.FromMinutes(1));

	public static QueryKey<int, TeamDto> Team(int id) => new("teams.by-id", id);
	public static QueryKey<int> UnreadCount { get; } = new("inbox.unread");
	public static QueryKey<UserDto[]> Favorites { get; } = new("users.favorites");
	public static QueryGroup Searches { get; } = new("users.search");
	public static QueryKey<UserFilter, UserPage> Search(UserFilter input)
		=> new(Searches.Name, input);
}
```

The factory receives the injected service on each call. Never put a definition that holds a scoped service in a static field. Use the definition's `Key` for cache lookups or call `ById` directly.

### Configure the pages

In `Program.cs`, replace the default registration with this one. The profile definition sets its own freshness window. Other queries inherit this host's one-minute window unless they override it. The package default is zero.

```csharp
using BlazorQueries;

builder.Services.AddBlazorQueries(options =>
{
	options.StaleTime = TimeSpan.FromMinutes(1);
});
```

Add the following directives to `Components/Pages/_Imports.razor`. Keep the toolbar outside this folder.

```razor
@using DirectoryApp
@using BlazorQueries
@inherits QueryComponentBase
```

For a fixed profile, inject `IUserApi` as `Api` in the component. Pass its method directly so the key supplies the ID.

```razor
@if (Profile.HasData)
{
	<p>@Profile.Data?.Name</p>
}

@code
{
	private QueryResult<UserDto> Profile =>
		UseQuery(UserQueries.ById(42), Api.GetByIdAsync);
}
```
