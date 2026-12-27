# Load and update a todo list

Build a `TodoList.razor` component that loads todos and refreshes the list after you add one. Start with the [quick start](../README.md#quick-start) to install the package, register the query client, and set up `_Imports.razor`.

## Create the HTTP service

Put the model and service in `TodoService.cs`. This example assumes an API with two endpoints.

- `GET api/todos` returns a JSON array such as `[{"id":1,"title":"Check the release notes"}]`.
- `POST api/todos` accepts a body such as `{"title":"Review pull request"}`. It returns a successful status code when it adds the item.

```csharp
using System.Net.Http.Json;

public sealed record Todo(int Id, string Title);

public sealed class TodoService(HttpClient http)
{
	public async Task<Todo[]> GetTodosAsync(CancellationToken ct) =>
		await http.GetFromJsonAsync<Todo[]>("api/todos", ct) ?? [];

	public async Task AddTodoAsync(string title, CancellationToken ct)
	{
		using var response = await http.PostAsJsonAsync("api/todos", new { title }, ct);
		response.EnsureSuccessStatusCode();
	}
}
```

The service passes the cancellation token to both requests. `EnsureSuccessStatusCode` turns a rejected POST into a failed mutation so the client skips invalidation.

## Register the service

Configure your app's `HttpClient` with the API base address. In `Program.cs`, register the service alongside the query client before `builder.Build()`.

```csharp
using FeralBool.BlazorQuery;

builder.Services.AddBlazorQuery();
builder.Services.AddScoped<TodoService>();
```

## Display and add todos

Create `TodoList.razor` in the folder that inherits `QueryComponentBase`. If you put the service and model in a namespace, import it in `_Imports.razor`.

```razor
@inject TodoService Api

@if (Todos.IsLoading)
{
	<p>Loading todos…</p>
}
@if (Todos.HasData)
{
	<ul>
		@foreach (var todo in Todos.Data ?? [])
		{
			<li @key="todo.Id">@todo.Title</li>
		}
	</ul>
}
@if (Todos.IsError)
{
	<button @onclick="Todos.RefetchAsync">Retry loading todos</button>
}

<button disabled="@AddTodo.IsPending" @onclick="SubmitAsync">Add todo</button>
@if (_error is not null)
{
	<p role="alert">@_error</p>
}

@code
{
	private static readonly QueryKey<Todo[]> TodosKey = new("todos");

	private QueryResult<Todo[]> Todos => UseQuery(TodosKey, Api.GetTodosAsync);

	private MutationResult<string> AddTodo
	{
		get => field ??= UseMutation<string>(
			Api.AddTodoAsync, options => options.Invalidate(TodosKey));
	}

	private string? _error;

	private async Task SubmitAsync()
	{
		if (AddTodo.IsPending)
		{
			return;
		}

		_error = null;
		try
		{
			await AddTodo.ExecuteAsync("Review pull request");
		}
		catch (HttpRequestException)
		{
			_error = "Could not add the todo.";
		}
		catch (OperationCanceledException)
		{
			_error = "Could not confirm the write. Check the list before trying again.";
		}
	}
}
```

Render `<TodoList />` on an interactive page. The first request starts after the interactive render. The `Todos` property reads a new snapshot on each render. The C# 14 `field` keyword keeps the same mutation handle while the write and refresh run.

## Check the result

1. Select **Add todo**. The button stays disabled until the write and refresh finish. The list should now include **Review pull request**.
2. Render a second `<TodoList />` on the same page. Add another item in either component. Both lists should update after one shared refresh.
3. If the POST succeeds but the refresh fails, select **Retry loading todos**. The button repeats only the GET.

See [mutations](public-api.md#mutations) for cancellation behavior and [query results](public-api.md#queryresultt) for the states you can display.
