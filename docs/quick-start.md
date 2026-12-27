# Quick start

Build a page that shows the stars and forks for [BlazorQueries](https://github.com/FeralBool/BlazorQueries). Then put a second copy of the component on the page and watch both update after one request.

[Install BlazorQueries](../README.md#installation) in an interactive .NET 10 Blazor app. This example uses GitHub's public API. You don't need a token.

## Read the repository

Create `GitHubApi.cs` in your app. The query key supplies `fullName`, such as `FeralBool/BlazorQueries`. The service passes the cancellation token to the HTTP request.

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

Open the [repository response](https://api.github.com/repos/FeralBool/BlazorQueries) to see the fields. The browser sends its own user agent. On Interactive Server the service supplies one. The JSON source generator keeps the model available in trimmed WebAssembly builds.

## Register the services

In `Program.cs`, put the `using` directive with the other imports. Add the registrations before `builder.Build()`.

```csharp
using BlazorQueries;

builder.Services.AddBlazorQueries();
builder.Services.AddScoped<GitHubApi>();
```

Add `@using BlazorQueries` and `@inherits QueryComponentBase` to the pages folder's `_Imports.razor`. If a page already inherits another base class, put the query in a child component that inherits `QueryComponentBase`.

## Show the repository

Create `RepositoryStats.razor` in that folder. This example assumes standalone WebAssembly or an app with global Interactive Server rendering. If your app sets the render mode per page, add `@rendermode InteractiveServer` below `@page`.

```razor
@page "/repository"
@inject GitHubApi GitHub

@if (Repo.IsLoading)
{
	<p role="status">Loading repository…</p>
}
@if (Repo.Data is { } repo)
{
	<h1><a href="@repo.Url">@repo.Name</a></h1>
	<p>@repo.Stars stars · @repo.Forks forks</p>
}
@if (Repo.IsError)
{
	<p role="alert">GitHub didn't return the latest counts.</p>
}
<button disabled="@Repo.IsFetching" @onclick="Repo.RefetchAsync">
	@(Repo.IsFetching ? "Fetching…" : Repo.IsError ? "Retry" : "Refresh")
</button>

@code
{
	private static readonly QueryKey<string, GitHubRepository> Key =
		new("github.repository", "FeralBool/BlazorQueries");

	private QueryResult<GitHubRepository> Repo =>
		UseQuery(Key, GitHub.GetRepositoryAsync,
			new QueryOptions { StaleTime = TimeSpan.FromMinutes(1) });
}
```

Open `/repository`. The first interactive render starts the request. Select **Refresh** to fetch again, even within the one-minute freshness window. The counts stay visible during the request. If it fails, you can retry without losing the previous result.

## See two components share one request

1. Put two `<RepositoryStats />` elements on another interactive page in the same folder.
2. Set a breakpoint on the HTTP call in `GetRepositoryAsync`. Open the new page with a full reload.
3. Continue past the breakpoint. Both components show the repository after one call.
4. Select **Refresh** on either component. Both buttons show **Fetching…** while the shared request runs.

On Interactive Server, check the server debugger for the HTTP call. On WebAssembly, you can also filter the browser's Network panel by `api.github.com`.

## Where to go next

- [Important defaults](important-defaults.md) explains when another visit triggers a request.
- [Prefetch on intent](blazor-examples.md#prefetch-on-intent) shares a definition between a link and its destination.
- [Rename a user](blazor-examples.md#rename-a-user) updates a profile and invalidates matching lists. Try the [local directory](../samples/Directory/README.md#try-writes-and-invalidation) to see the requests without writing to GitHub.
