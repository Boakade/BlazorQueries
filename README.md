![BlazorQueries](https://raw.githubusercontent.com/FeralBool/BlazorQueries/main/docs/assets/blazorqueries.svg)

# BlazorQueries

Fetch, cache, and refresh server data in .NET 10 Blazor. If a page and a sidebar ask for the same repository at the same time, BlazorQueries sends one request. Both components update when the result changes.

[Quick start](https://github.com/FeralBool/BlazorQueries/blob/main/docs/quick-start.md) · [Important defaults](https://github.com/FeralBool/BlazorQueries/blob/main/docs/important-defaults.md) · [Guides](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md) · [API reference](https://github.com/FeralBool/BlazorQueries/blob/main/docs/public-api.md) · [Run the sample](https://github.com/FeralBool/BlazorQueries/tree/main/samples/Directory)

## Installation

In a .NET 10 Interactive Server or standalone WebAssembly app, run this command beside the app's `.csproj`.

```sh
dotnet package add BlazorQueries --version 1.0.0 --project .
```

[Upgrading from FeralBool.BlazorQuery?](https://github.com/FeralBool/BlazorQueries/blob/main/docs/v1.0.0-preview.md#upgrade-an-existing-app)

## Quick start

Show the star count for this repository. Create `GitHubApi.cs` next to `Program.cs`. The service reads public data without a token.

```csharp
using System.Net.Http.Json;
using System.Text.Json.Serialization;

public sealed record GitHubRepository(
	[property: JsonPropertyName("full_name")] string Name,
	[property: JsonPropertyName("html_url")] string Url,
	[property: JsonPropertyName("stargazers_count")] int Stars,
	[property: JsonPropertyName("forks_count")] int Forks);

[JsonSerializable(typeof(GitHubRepository))]
internal partial class GitHubJson : JsonSerializerContext { }

public sealed class GitHubApi : IDisposable
{
	private readonly HttpClient _http = new();

	public GitHubApi()
	{
		if (!OperatingSystem.IsBrowser())
		{
			_http.DefaultRequestHeaders.UserAgent.ParseAdd("BlazorQueries/1.0");
		}
	}

	public async Task<GitHubRepository> GetRepositoryAsync(string fullName, CancellationToken ct)
	{
		var url = $"https://api.github.com/repos/{fullName}";
		return await _http.GetFromJsonAsync(url, GitHubJson.Default.GitHubRepository, ct)
			?? throw new HttpRequestException("GitHub returned an empty repository.");
	}

	public void Dispose() => _http.Dispose();
}
```

In `Program.cs`, put the `using` directive with the other imports. Add the two registration calls before `builder.Build()`.

```csharp
using BlazorQueries;

builder.Services.AddBlazorQueries();
builder.Services.AddScoped<GitHubApi>();
```

Create or update `Components/Pages/_Imports.razor` on Server or `Pages/_Imports.razor` in standalone WebAssembly. These directives apply to every component in that folder and its subfolders.

```razor
@using BlazorQueries
@inherits QueryComponentBase
```

Create `RepositoryStats.razor` in that folder. On Server, add `@rendermode InteractiveServer` below `@page` unless the app already uses global interactivity. Static rendering alone leaves the page at **Loading repository…**.

```razor
@page "/repository"
@inject GitHubApi GitHub

@if (Repo.IsLoading)
{
	<p role="status">Loading repository…</p>
}
@if (Repo.Data is { } repo)
{
	<a href="@repo.Url">@repo.Name</a>
	<span>@repo.Stars stars</span>
}
@if (Repo.IsError)
{
	<p role="alert">Could not load the latest count.</p>
}
<button disabled="@Repo.IsFetching" @onclick="Repo.RefetchAsync">
	@(Repo.IsFetching ? "Fetching…" : Repo.IsError ? "Retry" : "Refresh")
</button>

@code
{
	private static readonly QueryKey<string, GitHubRepository> Key =
		new("github.repository", "FeralBool/BlazorQueries");

	private QueryResult<GitHubRepository> Repo => UseQuery(Key, GitHub.GetRepositoryAsync);
}
```

Open `/repository`. After the first interactive render, `UseQuery` passes the repository name to `GetRepositoryAsync`. You should see the repository link and star count. Select **Refresh** to request the latest count. If GitHub returns an error, the previous count stays visible beside **Retry**.

Put two `<RepositoryStats />` elements on another interactive page in the same folder. Reload that page with a breakpoint on the HTTP call. Both components share one pending request. A refresh in either component updates both.

By default, cached results become stale immediately. A new subscriber can refresh stale data. Rerendering the same component alone makes no request. The [quick start](https://github.com/FeralBool/BlazorQueries/blob/main/docs/quick-start.md#show-the-repository) shows how to reuse results for a minute.

## Guides

- [Reuse a query across a link and a page](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md#prefetch-on-intent). Start the request on hover or keyboard focus.
- [Run dependent queries](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md#account-overview). Load a profile and an unread count together, then fetch the team once you know its ID.
- [Keep previous results while paging](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md#search-and-paging). Clear the old rows when the search term changes.
- [Update the cache after a mutation](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md#rename-a-user). Use the saved profile immediately and refresh the lists that show its name.
- [Invalidate a query after a write](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md#remove-a-favorite). When the API returns no data, request the updated favorites list.

## About

BlazorQueries is an independent project inspired by [TanStack Query](https://tanstack.com/query). It is not affiliated with or endorsed by TanStack.

[Contributing](https://github.com/FeralBool/BlazorQueries/blob/main/CONTRIBUTING.md) · [MIT license](https://github.com/FeralBool/BlazorQueries/blob/main/LICENSE)
