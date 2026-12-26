# Blazor component examples

These examples accompany the [1.0 proposal](v1.0.md) and [API reference](public-api.md). They assume interactive rendering, an existing HTTP service, and the normal Blazor imports for components, forms, and events.

Set up the base class once in the pages folder. Put a query in a `.razor.cs` property or a Razor local. The component base keeps subscriptions across renders. The [directory](#directory) shows a fixed key and [user details](#user-details) follows a changing route.

| I want to... | Example |
| --- | --- |
| Show a cached name without a request | [Cache-only read](#cache-only-read) |
| Fetch a value once in a Blazor event | [One-time read](#one-time-read) |
| Observe a list with a fixed query | [Directory](#directory) |
| Use a `.razor.cs` file and follow a route parameter | [User details](#user-details) |
| Warm a detail page before navigation | [Prefetch on intent](#prefetch-on-intent) |
| Load independent values and wait for a parent query | [Account overview](#account-overview) |
| Filter and page without losing the previous rows | [Search and paging](#search-and-paging) |
| Save a form and update other screens | [Rename a user](#rename-a-user) |
| Handle a write with no response body | [Remove a favorite](#remove-a-favorite) |
| Use an existing base class and an ordinary event handler | [Refresh from an existing component](#refresh-from-an-existing-component) |

## Shared application types

The snippets assume implicit .NET usings. Put the shared types and keys in `DirectoryApp` and the components in `DirectoryApp.Components.Pages`. The app already registers `IUserApi`. Its HTTP methods throw `HttpRequestException` for transport errors and unsuccessful responses. A completed write means the server accepted it. A list returns an empty array when there are no matches.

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

In `UserQueries.cs`, give each read a typed key. The keys contain no services or fetch functions. The app can reuse them for reads, cache writes, and invalidation.

```csharp
using DotNetBlazorQuery;

namespace DirectoryApp;

public static class UserQueries
{
    public static QueryKey<UserDto[]> All { get; } = new("users.all");
    public static QueryKey<int, UserDto> ById(int id) => new("users.by-id", id);
    public static QueryKey<int, TeamDto> Team(int id) => new("teams.by-id", id);
    public static QueryKey<int> UnreadCount { get; } = new("inbox.unread");
    public static QueryKey<UserDto[]> Favorites { get; } = new("users.favorites");
    public static QueryGroup Searches { get; } = new("users.search");
    public static QueryKey<UserFilter, UserPage> Search(UserFilter input)
        => new(Searches.Name, input);
}
```

In `Program.cs`, give this directory a one-minute freshness window so navigation can reuse prefetched results. The package default is zero.

```csharp
using DotNetBlazorQuery;

builder.Services.AddBlazorQuery(options =>
{
    options.StaleTime = TimeSpan.FromMinutes(1);
});
```

Add these lines to `Components/Pages/_Imports.razor` or the equivalent pages folder. Import the app namespace containing the types above as well. Keep the example components under that folder except for the independent toolbar.

```razor
@using DotNetBlazorQuery
@inherits QueryComponentBase
```

For a constant ID, declare a local before the markup that uses it.

```razor
@{
    var user = UseQuery(UserQueries.ById(42), ct => Api.GetByIdAsync(42, ct));
}
```

## Cache-only read

`RecentUserLink.razor` can show a name from a previously visited profile. If the profile is missing, the link still works and displays the ID. Rendering a list of these links sends no profile requests.

```razor
@{
    UserDto? user = QueryClient.GetData(UserQueries.ById(Id));
}

<a href="@($"/users/{Id}")">@(user?.Name ?? $"User {Id}")</a>

@code {
    [Parameter, EditorRequired] public int Id { get; set; }
}
```

The lookup accepts stale data. A cache change alone won't rerender this link. The next time Blazor renders it, the lookup sees the latest value. Use [`UseQuery`](#user-details) for live updates.

For a count, zero can mean either an empty inbox or a cache miss. Use `TryGetData` to tell them apart.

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

`UnreadSnapshot.razor` takes a snapshot on demand. Blazor rerenders around the awaited click handler. The client can reuse a fresh count. Later changes elsewhere do not update this snapshot. See [account overview](#account-overview) for a live count.

```razor
@inject IUserApi Api

<button @onclick="CountAsync">Check unread messages</button>
<span role="status">@_message</span>

@code {
    private string _message = "";

    private async Task CountAsync()
    {
        try
        {
            var count = await QueryClient.FetchAsync(UserQueries.UnreadCount, Api.GetUnreadCountAsync);
            _message = $"Unread messages: {count}";
        }
        catch (HttpRequestException)
        {
            _message = "Could not read the count. Try again.";
        }
    }
}
```

## Directory

`DirectoryPage.razor` needs no `@code` section. The error and data blocks are independent. When a refresh fails, the links stay available.

```razor
@page "/users"
@inject IUserApi Api

@{
    var people = UseQuery(UserQueries.All, Api.GetAllAsync);
}

<h1>Directory</h1>

@if (people.IsLoading)
{
    <p role="status">Loading users…</p>
}
@if (people.TryGetData(out var rows))
{
    @if (rows.Length == 0)
    {
        <p>No users yet.</p>
    }
    <ul>
        @foreach (var person in rows)
        {
            <li @key="person.Id">
                <UserLink Id="person.Id" Name="@person.Name" />
            </li>
        }
    </ul>
}
@if (people.IsError)
{
    <p role="alert">Could not load the latest directory.</p>
    <button @onclick="people.RefetchAsync">Retry</button>
}
```

## User details

Declare the query in `Components/Pages/UserDetails.razor.cs`. The partial class shares the injected `Api` property with the markup. Its namespace must match the generated component. C# files need their own imports. See [Blazor partial classes](https://learn.microsoft.com/en-us/aspnet/core/blazor/components/?view=aspnetcore-10.0#partial-class-support).

```csharp
using DotNetBlazorQuery;
using Microsoft.AspNetCore.Components;

namespace DirectoryApp.Components.Pages;

public partial class UserDetails
{
    [Parameter] public int Id { get; set; }

    private QueryResult<UserDto> Profile =>
        UseQuery(UserQueries.ById(Id), Api.GetByIdAsync);
}
```

In `Components/Pages/UserDetails.razor`, read the property directly. Each read in the render uses the same observation. Navigate from `/users/42` to `/users/43` while the first request is pending. The new selection must never display user 42.

```razor
@page "/users/{Id:int}"
@inject IUserApi Api

@if (Profile.IsLoading)
{
    <p role="status">Loading profile…</p>
}
@if (Profile.TryGetData(out var person))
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
        ? "Refresh failed. Showing the last saved profile."
        : "Could not load this profile.")</p>
}
<button disabled="@Profile.IsFetching" @onclick="Profile.RefetchAsync">
    @(Profile.IsError ? "Retry" : "Refresh")
</button>
```

The form is keyed by the person ID. A background refresh of the same user preserves unsaved input. A different person gets a fresh form.

## Prefetch on intent

`UserLink.razor` warms the same entry on pointer entry or keyboard focus. A failed prefetch does not block navigation. Clicking immediately joins a pending request.

```razor
@inject IUserApi Api

<a href="@($"/users/{Id}")"
   @onpointerenter="WarmAsync"
   @onfocus="WarmAsync">@Name</a>

@code {
    [Parameter, EditorRequired] public int Id { get; set; }
    [Parameter, EditorRequired] public string Name { get; set; } = "";

    private Task WarmAsync() =>
        QueryClient.PrefetchAsync(UserQueries.ById(Id), Api.GetByIdAsync);
}
```

## Account overview

`AccountOverview.razor` starts the user and unread count independently. The team query waits for the selected user's team ID. Zero unread messages is a successful result. A failed team request leaves the other panels usable.

```razor
@inject IUserApi Api

@{
    var user = UseQuery(UserQueries.ById(UserId), Api.GetByIdAsync);
    var unread = UseQuery(UserQueries.UnreadCount, Api.GetUnreadCountAsync,
        new QueryOptions { StaleTime = TimeSpan.FromSeconds(15) });
}

@if (unread.TryGetData(out var count))
{
    <p>Unread messages: @count</p>
}
else if (unread.IsLoading)
{
    <p>Checking messages…</p>
}
@if (unread.IsError)
{
    <button @onclick="unread.RefetchAsync">Retry unread count</button>
}

@if (user.TryGetData(out var person))
{
    var teamQuery = UseQuery(UserQueries.Team(person.TeamId), Api.GetTeamAsync);
    <h2>@person.Name</h2>
    @if (teamQuery.TryGetData(out var team))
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
else if (user.IsLoading)
{
    <p>Loading profile…</p>
}
@if (user.IsError)
{
    <button @onclick="user.RefetchAsync">Retry profile</button>
}

@code {
    [Parameter] public int UserId { get; set; }
}
```

The branch declares the team query only after the profile arrives. If the profile changes, the old team disappears as soon as its parent has no data. A failed refresh that preserves the current profile also preserves the dependency.

## Search and paging

`UserSearch.razor` keeps typing local until submit. The parent owns the search term. The results component owns its page number. Blazor's `@key` gives each new term a fresh component, so a previous search never appears as a placeholder for a different term.

```razor
@page "/users/search"

<form @onsubmit="Apply" @onsubmit:preventDefault>
    <label>Find users <input @bind="_draft" @bind:event="oninput" /></label>
    <button type="submit">Search</button>
</form>

<UserResults @key="_term" Term="@_term" />

@code {
    private string _draft = "";
    private string _term = "";

    private void Apply() => _term = _draft.Trim();
}
```

`UserResults.razor` renders the list and owns the paging buttons. The paging buttons only change the page number. The next render builds the key from the new page number.

```razor
@inject IUserApi Api

@{
    var results = UseQuery(
        UserQueries.Search(new UserFilter(Term, _page)),
        Api.SearchAsync,
        new QueryOptions { KeepPreviousData = true });
}

@if (results.IsLoading)
{
    <p role="status">Loading page @_page…</p>
}
@if (results.TryGetData(out var page))
{
    @if (results.IsPlaceholderData)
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
    <button disabled="@(!page.HasNext || results.IsPlaceholderData)"
            @onclick="() => GoTo(_page + 1)">Next</button>
}
@if (results.IsError)
{
    <p role="alert">Could not load page @_page.</p>
    <button @onclick="results.RefetchAsync">Retry</button>
}
<button disabled="@(_page == 1 || results.IsPlaceholderData)"
        @onclick="() => GoTo(_page - 1)">Previous</button>

@code {
    [Parameter, EditorRequired] public string Term { get; set; } = "";
    private int _page = 1;

    private void GoTo(int page) => _page = page;
}
```

If the new page fails, Retry targets that page. Previous remains available so the user can return to cached results. Placeholder rows never determine whether the next page exists.

## Rename a user

`RenameUser.razor` edits a local draft. The write examples use C# 14’s `field` keyword to create each mutation handle once on first access. A query local can be read again on every render, but a pending mutation must keep its original handle. Blazor renders the pending and completed states around the awaited submit handler. The mutation refreshes lists whose contents or ordering might have changed. The keyed form captures its ID once. The client refreshes the detail even if the user leaves while saving and another component still displays that profile.

```razor
@inject IUserApi Api

<form @onsubmit="SaveAsync" @onsubmit:preventDefault>
    <label>Name <input required @bind="Name" @bind:event="oninput"
                       disabled="@Save.IsPending" /></label>
    <button type="submit" disabled="@(Save.IsPending || string.IsNullOrWhiteSpace(Name))">
        @(Save.IsPending ? "Saving…" : "Save")
    </button>
</form>
@if (_message is not null)
{
    <p role="status">@_message</p>
}

@code {
    [Parameter, EditorRequired] public int Id { get; set; }
    [Parameter, EditorRequired] public string CurrentName { get; set; } = "";
    private string? _draft;
    private string Name { get => _draft ?? CurrentName; set => _draft = value; }
    private string? _message;
    private MutationResult<RenameRequest, UserDto> Save
    {
        get => field ??= UseMutation<RenameRequest, UserDto>(Api.RenameAsync, options => options
            .Invalidate(UserQueries.ById(Id))
            .Invalidate(UserQueries.All)
            .Invalidate(UserQueries.Searches)
            .Invalidate(UserQueries.Favorites));
    }

    private async Task SaveAsync()
    {
        if (Save.IsPending || string.IsNullOrWhiteSpace(Name)) return;

        _message = null;
        try
        {
            var saved = await Save.ExecuteAsync(new RenameRequest(Id, Name.Trim()));
            _draft = null;
            _message = $"Saved as {saved.Name}.";
        }
        catch (HttpRequestException)
        {
            _message = "Save failed. Your edit is still here.";
        }
    }
}
```

The save button stays disabled through the configured refreshes. A failed save keeps the draft. A successful save clears it so later changes to `CurrentName` reach the input. If the profile refresh fails, the confirmation shows the saved name and the parent displays its last known profile with Retry.

## Remove a favorite

`Favorites.razor` uses the overload for a service returning `Task`. The row stays visible until the server accepts the change and the list reloads. A failed save leaves the list intact.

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
@if (_error is not null)
{
    <p role="alert">@_error</p>
}

@code {
    private string? _error;
    private MutationResult<int> Remove
    {
        get => field ??= UseMutation<int>(Api.RemoveFavoriteAsync, options => options
            .Invalidate(UserQueries.Favorites));
    }

    private async Task RemoveAsync(int id)
    {
        if (Remove.IsPending) return;

        _error = null;
        try
        {
            await Remove.ExecuteAsync(id);
        }
        catch (HttpRequestException)
        {
            _error = "Could not remove the favorite.";
        }
    }
}
```

One mutation handle allows one pending operation. Use a keyed child component with its own handle per row if independent rows should save concurrently.

## Refresh from an existing component

`DirectoryToolbar.razor` sits outside the pages folder. It keeps its existing base class and injects the client directly. It tells every open search result to refresh and leaves inactive pages stale. Each list owns its own loading and error display.

```razor
@using DotNetBlazorQuery
@inject IQueryClient Client

<button @onclick="RefreshAsync">Refresh search results</button>

@code {
    private Task RefreshAsync() => Client.InvalidateAsync(UserQueries.Searches);
}
```

A toolbar can also invalidate one page with `UserQueries.Search(new UserFilter("ann", 2))`. The type system prevents passing the whole group to `SetData`.
