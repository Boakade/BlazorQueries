![BlazorQueries](https://raw.githubusercontent.com/FeralBool/BlazorQueries/main/docs/assets/blazorqueries.svg)

# BlazorQueries

Fetch, cache, and refresh server data in .NET 10 Blazor. If a page and a sidebar ask for the same repository at the same time, BlazorQueries sends one request. Both components update when the result changes.

[Quick start](https://github.com/FeralBool/BlazorQueries/blob/main/docs/quick-start.md) · [Important defaults](https://github.com/FeralBool/BlazorQueries/blob/main/docs/important-defaults.md) · [Guides](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md) · [API reference](https://github.com/FeralBool/BlazorQueries/blob/main/docs/public-api.md) · [Run the sample](https://github.com/FeralBool/BlazorQueries/tree/main/samples/Directory)

## Installation

Use an Interactive Server or standalone WebAssembly app on .NET 10. For the source preview, clone the repository beside your app. Run these commands in the folder that contains your app's `.csproj`.

```sh
git clone https://github.com/FeralBool/BlazorQueries.git ../BlazorQueries
dotnet reference add ../BlazorQueries/src/BlazorQueries/BlazorQueries.csproj --project .
```

If you use a NuGet feed that contains the preview, install the package instead of adding a project reference.

```sh
dotnet package add BlazorQueries --version 1.0.0-preview.1 --project .
```

[Upgrading from FeralBool.BlazorQuery?](https://github.com/FeralBool/BlazorQueries/blob/main/docs/v1.0.0-preview.md#upgrade-an-existing-app)

## Quick start

Let's show the star count for this repository. Copy [GitHubApi.cs](https://github.com/FeralBool/BlazorQueries/blob/main/docs/quick-start.md#read-the-repository) into your app. Register both services in `Program.cs` before `builder.Build()`.

```csharp
using BlazorQueries;

builder.Services.AddBlazorQueries();
builder.Services.AddScoped<GitHubApi>();
```

Add these lines to `_Imports.razor` in the folder that contains your query components.

```razor
@using BlazorQueries
@inherits QueryComponentBase
```

Create `RepositoryStats.razor` in that folder and open `/repository` with interactivity enabled.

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
	<button @onclick="Repo.RefetchAsync">Retry</button>
}

@code
{
	private static readonly QueryKey<string, GitHubRepository> Key =
		new("github.repository", "FeralBool/BlazorQueries");

	private QueryResult<GitHubRepository> Repo => UseQuery(Key, GitHub.GetRepositoryAsync);
}
```

`UseQuery` passes the repository name from the key to `GetRepositoryAsync`. Read `Repo` in the markup to subscribe. If a refresh fails, the last star count stays visible beside **Retry**.

## Guides

- [Reuse a query across a link and a page](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md#prefetch-on-intent). Start the request on hover or keyboard focus.
- [Run dependent queries](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md#account-overview). Load a profile and an unread count together, then fetch the team once you know its ID.
- [Keep previous results while paging](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md#search-and-paging). Clear the old rows when the search term changes.
- [Update the cache after a mutation](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md#rename-a-user). Use the saved profile immediately and refresh the lists that show its name.
- [Invalidate a query after a write](https://github.com/FeralBool/BlazorQueries/blob/main/docs/blazor-examples.md#remove-a-favorite). When the API returns no data, request the updated favorites list.

## About

BlazorQueries is an independent project inspired by [TanStack Query](https://tanstack.com/query). It is not affiliated with or endorsed by TanStack.

[Contributing](https://github.com/FeralBool/BlazorQueries/blob/main/CONTRIBUTING.md) · [MIT license](https://github.com/FeralBool/BlazorQueries/blob/main/LICENSE)
