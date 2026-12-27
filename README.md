![FeralBool.BlazorQuery icon](https://raw.githubusercontent.com/FeralBool/BlazorQuery/0.1.0/docs/assets/blazorquery.svg)

# FeralBool.BlazorQuery

[![NuGet](https://img.shields.io/nuget/v/FeralBool.BlazorQuery.svg)](https://www.nuget.org/packages/FeralBool.BlazorQuery)

FeralBool.BlazorQuery brings [TanStack Query](https://tanstack.com/query)'s approach to server state management to Blazor. It provides typed queries, shared caching, background refetching, mutations, and cache invalidation through idiomatic C# APIs.

## Documentation

[Quick start](#quick-start) · [Blazor examples](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/docs/blazor-examples.md) · [API reference](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/docs/public-api.md) · [Sample app](https://github.com/FeralBool/BlazorQuery/tree/1.0.0-preview/samples/Directory) · [Contributing](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/CONTRIBUTING.md)

## Features

- [Typed query definitions](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/docs/public-api.md#query-options) shared by `UseQuery`, `FetchAsync`, and `PrefetchAsync`
- [Configurable freshness, retries, and cache lifetime](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/docs/public-api.md#registration)
- [Parallel and dependent queries](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/docs/blazor-examples.md#account-overview)
- [Prefetching](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/docs/blazor-examples.md#prefetch-on-intent) and request cancellation
- [Pagination with previous results](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/docs/blazor-examples.md#search-and-paging)
- [Mutations](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/docs/public-api.md#mutations) that store a server response and refresh affected lists

## Quick start

FeralBool.BlazorQuery supports standalone Blazor WebAssembly and Interactive Server on .NET 10.

### Installation

Install the package from your app's project directory. Before 1.0, minor releases may change the API.

```shell
dotnet package add FeralBool.BlazorQuery --version 1.0.0-preview.1
```

Existing `0.1.0` calls still work. The [preview guide](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/docs/blazor-examples.md#prefetch-on-intent) shows how to share a profile definition across a link and a page.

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

	private QueryOptions<Todo[]> List => QueryOptions.Create(TodosKey, Api.GetTodosAsync, TimeSpan.FromMinutes(1));
	private QueryResult<Todo[]> Todos => UseQuery(List);

	private MutationResult<string> AddTodo
	{
		get => field ??= UseMutation<string>(
			Api.AddTodoAsync, options => options.Invalidate(TodosKey));
	}
}
```

Read `Todos.HasData` and `Todos.Data` in the markup to subscribe to the list. Use `await QueryClient.PrefetchAsync(List)` to warm the cache or `await QueryClient.FetchAsync(List, staleTime: TimeSpan.Zero)` for a current value. In a click handler, call `await AddTodo.ExecuteAsync("Review pull request")`.

[See the complete example](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/docs/todos.md) for `TodoService`, registration, and the full Razor component.

## Acknowledgment

BlazorQuery is an independent open-source project inspired by TanStack Query. It is not affiliated with or endorsed by TanStack.

## License

[MIT](https://github.com/FeralBool/BlazorQuery/blob/1.0.0-preview/LICENSE)
