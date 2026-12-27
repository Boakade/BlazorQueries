<p align="center">
  <img src="src/FeralBool.BlazorQuery/icon.png" alt="" width="80" />
</p>

# FeralBool.BlazorQuery

FeralBool.BlazorQuery shares requests across Blazor components, caches results and refreshes affected queries after a write. It is an independent community project inspired by [TanStack Query](https://tanstack.com/query).

## Documentation

[Quick start](#quick-start) · [Blazor examples](docs/blazor-examples.md) · [API reference](docs/public-api.md) · [Sample app](samples/Directory/README.md) · [Contributing](CONTRIBUTING.md)

## Features

- Typed query keys and shared requests across components
- [Configurable freshness, retries, and cache lifetime](docs/public-api.md#registration)
- [Parallel and dependent queries](docs/blazor-examples.md#account-overview)
- [Prefetching](docs/blazor-examples.md#prefetch-on-intent) and request cancellation
- [Pagination with previous results](docs/blazor-examples.md#search-and-paging)
- [Mutations](docs/public-api.md#mutations) that refresh affected queries on success

## Quick start

FeralBool.BlazorQuery supports standalone Blazor WebAssembly and Interactive Server on .NET 10.

### Installation

Version `0.1.0` is available locally for feedback. Before 1.0, minor releases may change the API. Build the package from the repository root.

```shell
dotnet pack src/FeralBool.BlazorQuery -c Release -o .audit/feed
```

Add the absolute path to `.audit/feed` as a NuGet source alongside NuGet.org. In your app's project directory, install the package.

```shell
dotnet package add FeralBool.BlazorQuery --version 0.1.0
```

If you used an earlier local build, remove its package reference, change your C# and Razor imports to `FeralBool.BlazorQuery`, and rebuild. The query and mutation APIs are unchanged.

### Register the query client

In `Program.cs`, register the client before `builder.Build()`.

```csharp
using FeralBool.BlazorQuery;

builder.Services.AddBlazorQuery();
```

Add these directives to `_Imports.razor` in your components folder.

```razor
@using FeralBool.BlazorQuery
@inherits QueryComponentBase
```

### Queries, mutations, and invalidation

Pass your service methods to `UseQuery` and `UseMutation`. In this excerpt, a successful write invalidates `TodosKey` and refreshes the list.

```razor
@inject TodoService Api

@code
{
	private static readonly QueryKey<Todo[]> TodosKey = new("todos");

	private QueryResult<Todo[]> Todos => UseQuery(TodosKey, Api.GetTodosAsync);

	private MutationResult<string> AddTodo
	{
		get => field ??= UseMutation<string>(
			Api.AddTodoAsync, options => options.Invalidate(TodosKey));
	}
}
```

Read `Todos.HasData` and `Todos.Data` in the markup to subscribe to the list. In a click handler, call `await AddTodo.ExecuteAsync("Review pull request")`.

[See the complete example](docs/todos.md) for `TodoService`, registration, and the full Razor component.
