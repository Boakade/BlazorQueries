<p align="center">
  <img src="https://raw.githubusercontent.com/FeralBool/BlazorQuery/0.1.0/src/FeralBool.BlazorQuery/icon.png" alt="" width="80" />
</p>

# FeralBool.BlazorQuery

FeralBool.BlazorQuery shares requests across Blazor components, caches results and refreshes affected queries after a write. It is an independent community project inspired by [TanStack Query](https://tanstack.com/query).

## Documentation

[Quick start](#quick-start) · [Blazor examples](https://github.com/FeralBool/BlazorQuery/blob/0.1.0/docs/blazor-examples.md) · [API reference](https://github.com/FeralBool/BlazorQuery/blob/0.1.0/docs/public-api.md) · [Sample app](https://github.com/FeralBool/BlazorQuery/tree/0.1.0/samples/Directory) · [Contributing](https://github.com/FeralBool/BlazorQuery/blob/0.1.0/CONTRIBUTING.md)

## Features

- Typed query keys and shared requests across components
- [Configurable freshness, retries, and cache lifetime](https://github.com/FeralBool/BlazorQuery/blob/0.1.0/docs/public-api.md#registration)
- [Parallel and dependent queries](https://github.com/FeralBool/BlazorQuery/blob/0.1.0/docs/blazor-examples.md#account-overview)
- [Prefetching](https://github.com/FeralBool/BlazorQuery/blob/0.1.0/docs/blazor-examples.md#prefetch-on-intent) and request cancellation
- [Pagination with previous results](https://github.com/FeralBool/BlazorQuery/blob/0.1.0/docs/blazor-examples.md#search-and-paging)
- [Mutations](https://github.com/FeralBool/BlazorQuery/blob/0.1.0/docs/public-api.md#mutations) that refresh affected queries on success

## Quick start

FeralBool.BlazorQuery supports standalone Blazor WebAssembly and Interactive Server on .NET 10.

### Installation

Install the package from your app's project directory. Before 1.0, minor releases may change the API.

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

[See the complete example](https://github.com/FeralBool/BlazorQuery/blob/0.1.0/docs/todos.md) for `TodoService`, registration, and the full Razor component.

## License

[MIT](https://github.com/FeralBool/BlazorQuery/blob/0.1.0/LICENSE)
