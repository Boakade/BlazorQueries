# Blazor examples

[Install BlazorQueries](../README.md#installation). In `Program.cs`, add `using BlazorQueries;` and call `builder.Services.AddBlazorQueries()` before `builder.Build()`. Each example supplies its own data.

Copy any block into a new page such as `Demo.razor`. For per-page Interactive Server, add `@rendermode InteractiveServer` below `@page`. Open the page at the route on its first line.

| Task | API |
| --- | --- |
| [Load a list](#load-a-list) | `UseQuery` |
| [Refresh a result](#refresh-a-result) | `RefetchAsync` |
| [Retry a failed read](#retry-a-failed-read) | `IsError` |
| [Change the query key](#change-the-query-key) | `QueryKey<TArg, T>` |
| [Read the cache](#cache-only-read) | `GetData` |
| [Distinguish zero from missing data](#check-for-a-cached-zero) | `TryGetData` |
| [Fetch on click](#one-time-read) | `FetchAsync` |
| [Prefetch on hover](#prefetch-on-intent) | `PrefetchAsync` |
| [Load two results independently](#parallel-queries) | Two `UseQuery` calls |
| [Wait for another query](#dependent-queries) | Conditional `UseQuery` |
| [Search on submit](#search-on-submit) | A key with a search term |
| [Keep rows visible between pages](#paging) | `KeepPreviousData` |
| [Save a name to the cache](#rename-a-user) | `UseMutationWithCacheUpdate` |
| [Handle a failed write](#remove-a-favorite) | `UseMutation` |
| [Refresh related queries](#refresh-a-group) | `InvalidateAsync` |

## Load a list

The page shows **Loading…**, then **Ada, Ben**.

```razor
@page "/examples/list"
@using BlazorQueries
@inherits QueryComponentBase

@{
	var key = new QueryKey<string[]>("names");
	var names = UseQuery(key, LoadAsync);
}
@if (names.IsLoading) { <p>Loading…</p> }
@if (names.Data is { } rows) { <p>@string.Join(", ", rows)</p> }

@code {
	private static async Task<string[]> LoadAsync(CancellationToken ct)
	{
		await Task.Delay(500, ct);
		return ["Ada", "Ben"];
	}
}
```

## Refresh a result

Select **Refresh**. The previous number stays visible while the next read runs.

```razor
@page "/examples/refresh"
@using BlazorQueries
@inherits QueryComponentBase

@{
	var result = UseQuery(new QueryKey<int>("read-number"), ReadAsync);
}
@if (result.HasData) { <p>Read @result.Data</p> }
<button disabled="@result.IsFetching" @onclick="result.RefetchAsync">Refresh</button>

@code {
	private int _reads;

	private async Task<int> ReadAsync(CancellationToken ct)
	{
		await Task.Delay(500, ct);
		return ++_reads;
	}
}
```

## Retry a failed read

The first read fails. Select **Retry** to see **Online**.

```razor
@page "/examples/retry"
@using BlazorQueries
@inherits QueryComponentBase

@{
	var status = UseQuery(new QueryKey<string>("status"), ReadAsync);
}
@if (status.IsError) { <button @onclick="status.RefetchAsync">Retry</button> }
<p>@status.Data</p>

@code {
	private int _attempts;

	private Task<string> ReadAsync(CancellationToken ct) => ++_attempts == 1
		? Task.FromException<string>(new HttpRequestException())
		: Task.FromResult("Online");
}
```

## Change the query key

Open `/examples/users/1`, then `/examples/users/2`. The key passes the current ID to the fetch function.

```razor
@page "/examples/users/{Id:int}"
@using BlazorQueries
@inherits QueryComponentBase

@{
	var key = new QueryKey<int, string>("user.name", Id);
	var name = UseQuery(key, (id, ct) => Task.FromResult($"User {id}"));
}
<p>@name.Data</p>

@code {
	[Parameter] public int Id { get; set; }
}
```

## Cache-only read

Select **Cache Ada**. `GetData` reads the saved value without fetching or subscribing.

```razor
@page "/examples/cache"
@using BlazorQueries
@inject IQueryClient Client

<p>@(Client.GetData(Key) ?? "No cached name")</p>
<button @onclick="Save">Cache Ada</button>

@code {
	private static readonly QueryKey<string> Key = new("cached-name");
	private void Save() => Client.SetData(Key, "Ada");
}
```

## Check for a cached zero

Select **Mark all read**. The label changes from **Unknown** to **Unread: 0**.

```razor
@page "/examples/unread"
@using BlazorQueries
@inject IQueryClient Client

@if (Client.TryGetData(Key, out var count)) { <p>Unread: @count</p> }
else { <p>Unknown</p> }
<button @onclick="() => Client.SetData(Key, 0)">Mark all read</button>

@code {
	private static readonly QueryKey<int> Key = new("unread-count");
}
```

## One-time read

Select **Check time**. The time stays fixed until you click again.

```razor
@page "/examples/once"
@using BlazorQueries
@inject IQueryClient Client

<button @onclick="CheckAsync">Check time</button>
<p>@_time</p>

@code {
	private string? _time;

	private async Task CheckAsync()
	{
		var key = new QueryKey<string>("clock");
		_time = await Client.FetchAsync(key, ct => Task.FromResult(DateTime.Now.ToString("T")));
	}
}
```

Inject `IQueryClient` directly when a component already has a base class.

## Prefetch on intent

Hover over **Show profile** or focus it with the keyboard. Wait a second, then click. The profile appears immediately.

```razor
@page "/examples/prefetch"
@using BlazorQueries
@inherits QueryComponentBase

<button @onpointerenter="WarmAsync" @onfocus="WarmAsync"
		@onclick="() => _show = true">Show profile</button>
@if (_show)
{
	var profile = UseQuery(Profile);
	<p>@(profile.Data ?? "Loading…")</p>
}

@code {
	private bool _show;
	private static readonly QueryOptions<string> Profile = QueryOptions.Create(
		new QueryKey<string>("profile"), LoadAsync, TimeSpan.FromMinutes(1));

	private Task WarmAsync() => QueryClient.PrefetchAsync(Profile);

	private static async Task<string> LoadAsync(CancellationToken ct)
	{
		await Task.Delay(1000, ct);
		return "Ada";
	}
}
```

## Parallel queries

The name appears first. The unread count loads independently.

```razor
@page "/examples/parallel"
@using BlazorQueries
@inherits QueryComponentBase

@{
	var name = UseQuery(new QueryKey<string>("my-name"), ct => Task.FromResult("Ada"));
	var unread = UseQuery(new QueryKey<int>("my-unread"), CountAsync);
}
<p>@name.Data</p>
@if (unread.TryGetData(out var count)) { <p>Unread: @count</p> }

@code {
	private static async Task<int> CountAsync(CancellationToken ct)
	{
		await Task.Delay(750, ct);
		return 3;
	}
}
```

## Dependent queries

The team query starts only after the first query returns a team ID.

```razor
@page "/examples/team"
@using BlazorQueries
@inherits QueryComponentBase

@{
	var teamId = UseQuery(new QueryKey<int>("my-team"), ct => Task.FromResult(7));
}
@if (teamId.TryGetData(out var id))
{
	var key = new QueryKey<int, string>("team.name", id);
	var team = UseQuery(key, (number, ct) => Task.FromResult($"Team {number}"));
	<p>@team.Data</p>
}
```

## Search on submit

Type **Ben** and select **Search**. Only the submitted term changes the key.

```razor
@page "/examples/search"
@using BlazorQueries
@inherits QueryComponentBase

<label>Name <input @bind="_draft" /></label>
<button @onclick="() => _term = _draft.Trim()">Search</button>
@if (_term.Length > 0)
{
	var key = new QueryKey<string, string[]>("search", _term);
	var results = UseQuery(key, SearchAsync);
	@if (results.Data is { } rows) { <p>@string.Join(", ", rows)</p> }
}

@code {
	private string _draft = "";
	private string _term = "";

	private static Task<string[]> SearchAsync(string term, CancellationToken ct)
	{
		string[] names = ["Ada", "Ben"];
		return Task.FromResult(names.Where(name => name.Contains(term)).ToArray());
	}
}
```

## Paging

Select **Next**. The previous page stays visible until the new page arrives.

```razor
@page "/examples/paging"
@using BlazorQueries
@inherits QueryComponentBase

@{
	var key = new QueryKey<int, string>("page", _page);
	var rows = UseQuery(key, LoadAsync, new QueryOptions { KeepPreviousData = true });
}
<p>@rows.Data</p>
@if (rows.IsPlaceholderData) { <p>Loading page @_page…</p> }
<button disabled="@rows.IsFetching" @onclick="() => _page++">Next</button>

@code {
	private int _page = 1;

	private static async Task<string> LoadAsync(int page, CancellationToken ct)
	{
		await Task.Delay(750, ct);
		return $"Page {page}";
	}
}
```

For filtered or account-specific data, [reset the pager when the filter or account changes](public-api.md#query-options).

## Rename a user

Select **Rename**. The mutation puts the saved name in the cache without another read.

```razor
@page "/examples/rename"
@using BlazorQueries
@inherits QueryComponentBase

@{
	var name = UseQuery(Key, ct => Task.FromResult(_saved));
}
<p>@name.Data</p>
<input aria-label="Name" @bind="_draft" />
<button disabled="@Save.IsPending" @onclick="() => Save.ExecuteAsync(_draft)">
	Rename
</button>

@code {
	private static readonly QueryKey<string> Key = new("display-name");
	private string _saved = "Ada";
	private string _draft = "Grace";

	private MutationResult<string, string> Save => field ??=
		UseMutationWithCacheUpdate<string, string>(
			(value, ct) => Task.FromResult(_saved = value.Trim()), _ => Key);
}
```

## Remove a favorite

The first removal fails. Select **Remove Ada** again to retry. The button disappears after the write succeeds.

```razor
@page "/examples/remove"
@using BlazorQueries
@inherits QueryComponentBase

@if (!_removed)
{
	<button disabled="@Remove.IsPending" @onclick="RemoveAsync">Remove Ada</button>
}
@if (Remove.IsError) { <p role="alert">Removal failed. Try again.</p> }
@if (_removed) { <p>No favorites left.</p> }

@code {
	private bool _removed;
	private int _attempts;

	private MutationResult<int> Remove => field ??= UseMutation<int>((id, ct) =>
		++_attempts == 1 ? Task.FromException(new HttpRequestException()) : Task.CompletedTask);

	private async Task RemoveAsync()
	{
		try { await Remove.ExecuteAsync(1); }
		catch (HttpRequestException) { return; }
		_removed = true;
	}
}
```

For a write that refreshes a shared list, see the [favorites quick start](quick-start.md#query-and-remove-favorites).

## Refresh a group

Select **Refresh both**. One invalidation refreshes both active keys named `scores`.

```razor
@page "/examples/group"
@using BlazorQueries
@inherits QueryComponentBase

@{
	var ada = UseQuery(new QueryKey<int, int>("scores", 1), ScoreAsync);
	var ben = UseQuery(new QueryKey<int, int>("scores", 2), ScoreAsync);
}
<p>Ada: @ada.Data · Ben: @ben.Data</p>
<button @onclick="RefreshAsync">Refresh both</button>

@code {
	private int _round;

	private Task<int> ScoreAsync(int id, CancellationToken ct) =>
		Task.FromResult(id + _round);

	private Task RefreshAsync()
	{
		_round++;
		return QueryClient.InvalidateAsync(new QueryGroup("scores"));
	}
}
```

[Run the full directory sample](../samples/Directory/README.md#try-the-directory)
