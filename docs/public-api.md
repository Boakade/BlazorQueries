# BlazorQueries API reference

Version `1.0.0` uses the `BlazorQueries` namespace. [Upgrade an existing app](v1.0.0-preview.md#upgrade-an-existing-app) or follow the [quick start](quick-start.md) for a working page. The snippets below use the [directory models and service](blazor-examples.md#shared-application-types).

| Goal | API |
| --- | --- |
| Configure a host | [AddBlazorQueries](#registration) |
| Identify a result or invalidate related queries | [QueryKey and QueryGroup](#typed-query-keys) |
| Share a read across components and event handlers | [QueryOptions.Create](#query-options) |
| Keep a component up to date | [UseQuery](#observing-a-query) |
| Display loading, data, and errors | [QueryResult](#queryresultt) |
| Distinguish a missing result from a valid default | [TryGetData](#trygetdata) |
| Read or update the cache directly | [IQueryClient](#iqueryclient) |
| Track a write and refresh affected queries | [UseMutation](#mutations) |

## `QueryResult<T>`

`UseQuery` returns a snapshot for one key and one render. A component reads a new snapshot when it renders again. The data and error checks are independent. A failed refresh can leave both visible.

```razor
@page "/users"
@inject IUserApi Api

@if (Users.IsLoading)
{
	<p>Loading users…</p>
}
@if (Users.HasData)
{
	<p>@Users.Data?.Length users</p>
}
@if (Users.IsError)
{
	<button @onclick="Users.RefetchAsync">Retry</button>
}

@code
{
	private QueryResult<UserDto[]> Users =>
		UseQuery(UserQueries.All, Api.GetAllAsync);
}
```

| Member | Meaning |
| --- | --- |
| `bool HasData` | A value is available for display, including a successful null or a placeholder. |
| `T? Data` | The displayed value, or `default(T)` when absent. |
| `bool TryGetData([MaybeNullWhen(false)] out T value)` | Copies `Data` to `value` and returns `HasData`. |
| `bool IsFetching` | A read is scheduled, running, or waiting to retry. |
| `bool IsLoading` | A read is pending without displayable data, equivalent to `IsFetching && !HasData`. |
| `Exception? Error`, `bool IsError` | The last read failure after retries, and whether that error exists. A running read hides the old error. Scheduling a first load without data also hides a failed prefetch. |
| `bool IsStale` | The selected key has no fresh value under this component's settings. |
| `bool IsPlaceholderData` | The displayed value belongs to a previous argument. |
| `DateTimeOffset? UpdatedAt` | Time of the last successful read or cache write for the selected key, or null. |
| `Task RefetchAsync()` | Forces a read or joins one in progress for this key. Read failures appear on the next result. A detached result cannot restart a query. |

| State | HasData | IsLoading | IsFetching | IsError | IsPlaceholderData |
| --- | --- | --- | --- | --- | --- |
| First load | No | Yes | Yes | No | No |
| First load failed | No | No | No | Yes | No |
| Loaded, including an empty list | Yes | No | No | No | No |
| Refresh in progress | Yes | No | Yes | No | No |
| Refresh failed | Yes | No | No | Yes | No |
| Previous page visible while the next loads | Yes | No | Yes | No | Yes |
| Cleared, before another read | No | No | No | No | No |

### TryGetData

Both forms answer a yes-or-no question and return the value through C#'s `out` parameter. Neither starts a request.

- `result.TryGetData(out var value)` checks what this component can display. It includes [previous rows during paging](#query-options).
- `QueryClient.TryGetData(key, out var value)` checks the cache for that exact key. It excludes placeholders.

For example, while page 2 loads for the first time, the result can return `true` with page 1's rows. The client lookup for page 2 returns `false`.

| Read result | Returned Boolean | Output value |
| --- | --- | --- |
| Unread count still missing | `false` | `0` |
| Inbox is empty | `true` | `0` |
| A Boolean query returned false | `true` | `false` |
| A nullable query returned null | `true` | `null` |

In this example, `out var person` declares a local variable. The key specifies a non-nullable `UserDto`, so the compiler permits `person.Name` inside the successful branch. For a nullable result type, the value can still be null there.

```razor
@if (Profile.TryGetData(out var person))
{
	<h1>@person.Name</h1>
}
```

The `Profile` getter uses the current route parameter. Declare it in `@code` or in the [code-behind file](blazor-examples.md#user-details).

```csharp
private QueryResult<UserDto> Profile =>
	UseQuery(UserQueries.ById(Id), Api.GetByIdAsync);
```

## Registration

`BlazorQueriesServiceCollectionExtensions.AddBlazorQueries` registers a scoped `IQueryClient` and returns the original service collection. Each Interactive Server circuit has its own cache. In standalone WebAssembly the default scope lasts for the app's lifetime.

With `using BlazorQueries;` in `Program.cs`, the default registration is one call.

```csharp
builder.Services.AddBlazorQueries();
```

`QueryComponentBase` requires the built-in scoped client. If you register a replacement or decorator as `IQueryClient`, component activation throws `InvalidOperationException`. Put application-specific HTTP logic in the service you pass to `UseQuery`.

The following directives in the pages folder's `_Imports.razor` give components in that folder and its subfolders access to the protected query and mutation methods.

```razor
@using BlazorQueries
@inherits QueryComponentBase
```

A component that needs an unrelated base class can [inject the client directly](blazor-examples.md#refresh-from-an-existing-component). The client provides imperative operations without a live subscription.

```csharp
public static IServiceCollection AddBlazorQueries(
	this IServiceCollection services,
	Action<BlazorQueriesOptions>? configure = null)

public sealed class BlazorQueriesOptions
{
	public TimeSpan StaleTime { get; set; }
	public TimeSpan GcTime { get; set; }
	public int RetryCount { get; set; }
}
```

| Option | Default | Effect |
| --- | --- | --- |
| `StaleTime` | Zero | How long a successful value stays fresh. A new subscriber can refresh immediately at zero. |
| `GcTime` | Five minutes | How long the client keeps an unused entry. Zero removes it as soon as it becomes unused. |
| `RetryCount` | Zero | Extra attempts after a failed read. Writes never retry automatically. |

Registration copies the settings and uses the host's `TimeProvider` or `TimeProvider.System`. Repeating an unconfigured registration has no effect. A second configured registration throws `InvalidOperationException`. Negative settings throw `ArgumentOutOfRangeException`.

Retry delays start at one second and double up to 30 seconds. Canceling the underlying read stops retries. A service timeout counts as a failure if the query's cancellation token remains active.

## Typed query keys

```csharp
QueryKey<T>(string name)
QueryKey<TArg, T>(string name, TArg argument) where TArg : notnull
QueryGroup(string name)
```

`QueryKey<T>` identifies a result of type `T`. `QueryKey<TArg, T>` derives from it and exposes the read-only `Argument`. Both keys and `QueryGroup` derive from `QueryTarget`, which exposes the read-only `Name`. Custom key subclasses are unsupported.

```csharp
public static class UserQueries
{
	public static QueryKey<UserDto[]> All { get; } = new("users.all");
	public static QueryKey<int, UserDto> ById(int id) => new("users.by-id", id);
	public static QueryGroup Searches { get; } = new("users.search");
	public static QueryKey<UserFilter, UserPage> Search(UserFilter input)
		=> new(Searches.Name, input);
}
```

Two keys share an entry when the following values match.

- The name, with an ordinal, case-sensitive comparison.
- The result type and the argument type, including whether an argument exists.
- The argument, according to `EqualityComparer<TArg>.Default`.

The service method does not participate in equality. All methods for the same key must represent the same read. Include every input that changes the result. Immutable records work well for filters. Arrays use reference equality by default.

A group matches the exact name across types and arguments. It can target invalidation only. Null names or arguments throw `ArgumentNullException`. Empty or whitespace names throw `ArgumentException`.

## Observing a query

`QueryComponentBase` derives from `ComponentBase` through [RenderBoundary](../src/BlazorQueries/Components/RenderBoundary.cs). It exposes these protected members and the [mutation methods](#mutations).

```csharp
IQueryClient QueryClient { get; }

QueryResult<T> UseQuery<T>(QueryOptions<T> query)

QueryResult<T> UseQuery<T>(QueryOptions<T> query, QueryOptions? options)

QueryResult<T> UseQuery<T>(
	QueryKey<T> key,
	Func<CancellationToken, Task<T>> fetch,
	QueryOptions? options = null)

QueryResult<T> UseQuery<TArg, T>(
	QueryKey<TArg, T> key,
	Func<TArg, CancellationToken, Task<T>> fetch,
	QueryOptions? options = null) where TArg : notnull
```

Reading a query property in the component's markup subscribes the component to the key. The [repository example](quick-start.md#show-the-repository) passes `GitHub.GetRepositoryAsync` directly to `UseQuery`.

Pass a [query definition](#query-options) to reuse the same read across a link and a page. The key overloads accept a function that takes a cancellation token, with or without the key's argument. The argument stays the same on every attempt. This keeps retries tied to the original ID even if a route parameter changes.

### Component lifecycle

| Event | Behavior |
| --- | --- |
| Render | A query in the component's own markup reads the current snapshot and records the key. An uncached query shows loading. |
| After interactive render | The component subscribes to new keys and releases unused ones. It checks for changes since the render, then starts or joins a read if needed. A read that already settled need not run again. |
| Repeat a key | Equal keys reuse a subscription. Rerendering, reordering calls, or creating a new delegate alone causes no request. Conflicting options for the same key in one render throw `InvalidOperationException`. |
| Change a key or hide a branch | The component follows the keys it still reads. A late response for an earlier key cannot replace the new selection. Other components keep their own subscriptions. |
| Read a property outside rendering | A getter reads a snapshot without subscribing. An event handler can call `RefetchAsync` on an attached result or use the client for another key. |
| Dispose | The component releases subscriptions and ignores pending render notifications. |

Automatic reads start after an interactive render. Prerendering can show cached data or loading markup. For data in the initial HTML, the app can await `FetchAsync` in a lifecycle method. The library does not transfer cached values between hosts.

Deferred child content that another component renders cannot establish a subscription for the parent. Declare the query in the parent's own markup or in a child with its own query.

Overrides of `OnAfterRender(bool)` and `Dispose(bool)` must call the base implementation. A component that implements `IAsyncDisposable` also needs to call `Dispose()` during async cleanup.

### Query options

Use `QueryOptions.Create(key, fetch)` or `QueryOptions.Create(key, fetch, staleTime)` to define a read. Both accept the same key and fetch pairs as `UseQuery`. The result is a `QueryOptions<T>` with a read-only `QueryKey<T> Key`. The definition binds the original argument for retries. Keep it within the lifetime of the services it captures. See the [profile factory](blazor-examples.md#give-each-read-a-key).

For a component, pass a separate `QueryOptions` to override freshness or keep previous rows. It has two init-only properties.

| Property | Default | Effect |
| --- | --- | --- |
| `TimeSpan? StaleTime` | `null` | Uses the definition's window, then the client default. Zero makes cached data immediately stale. Different components can use different windows for the same key. |
| `bool KeepPreviousData` | `false` | Shows the previous successful result while a new argument loads without data. |

Both selections must opt in and share the same name and types. Use one pager per component. The library cannot tell a page change from a filter or identity change. Include the user, tenant, and filter in the query key and in the component's `@key`. Include the page number only in the query key. See [search and paging](blazor-examples.md#search-and-paging).

The placeholder never enters the new key's cache. It disappears on failure, branch removal, or `Clear()`. The old page can still have a cached value after the new page fails.

## IQueryClient

The library supplies the scoped implementation. Null keys, targets, and fetch delegates throw `ArgumentNullException`.

```csharp
Task<T> FetchAsync<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
	CancellationToken cancellationToken = default)
Task<T> FetchAsync<TArg, T>(QueryKey<TArg, T> key, Func<TArg, CancellationToken, Task<T>> fetch,
	CancellationToken cancellationToken = default) where TArg : notnull
Task PrefetchAsync<T>(QueryKey<T> key, Func<CancellationToken, Task<T>> fetch,
	CancellationToken cancellationToken = default)
Task PrefetchAsync<TArg, T>(QueryKey<TArg, T> key, Func<TArg, CancellationToken, Task<T>> fetch,
	CancellationToken cancellationToken = default) where TArg : notnull
T? GetData<T>(QueryKey<T> key)
bool TryGetData<T>(QueryKey<T> key, [MaybeNullWhen(false)] out T value)
void SetData<T>(QueryKey<T> key, T value)
Task InvalidateAsync(QueryTarget target, CancellationToken cancellationToken = default)
void Clear()
```

| Method | Behavior |
| --- | --- |
| `FetchAsync` | Returns a fresh value using the global freshness window or waits for a shared read. Propagates the final service error. |
| `PrefetchAsync` | Uses the same freshness and sharing rules. Stores a success and suppresses service failures. Caller cancellation still propagates. |
| `GetData` | Returns the last successful value or `default(T)` on a miss. |
| `TryGetData` | Returns whether the exact key has a value. On a miss the output is `default(T)`. |
| `SetData` | Stores one value, updates its timestamp, clears errors and invalidation, and notifies subscribers. Pending fetch callers receive the replacement value. Late responses cannot overwrite it. |
| `InvalidateAsync` | Marks a key or group stale and waits for active queries to refresh. Inactive entries stay stale. Refresh errors appear on the queries. |
| `Clear` | Resets this scope's cache and cancels pending work. Late results cannot repopulate the cleared cache. |

### Fetch a definition

Call `await QueryClient.FetchAsync(query)` for a result or `await QueryClient.PrefetchAsync(query)` to warm the cache. Both accept a `QueryOptions<T>` definition, an optional `TimeSpan? staleTime`, and a final optional `CancellationToken cancellationToken`. Both propagate caller cancellation. Only prefetch suppresses service failures.

For one call, pass a nonnegative `staleTime`. Zero requests current data. Omit the argument or pass `null` to inherit the definition's window, then the client default. Other observers keep their own settings. See [prefetch on intent](blazor-examples.md#prefetch-on-intent).

Custom `IQueryClient` implementations can use definitions without a freshness window. Setting a window on the definition or call requires the client from `AddBlazorQueries`. Otherwise the extension throws `NotSupportedException`.

### Cache-only reads

These two lookups use the result type from the key. The second gives the caller a separate indication of whether the value exists.

```csharp
UserDto? user = QueryClient.GetData(UserQueries.ById(id));
if (QueryClient.TryGetData(UserQueries.ById(id), out var cached))
{
	Console.WriteLine(cached.Name);
}
```

Both methods return immediately. They create no entries or subscriptions and do not extend retention. An initial load without a value is a miss. A refresh, even one that fails, leaves the last success available. Eviction and `Clear()` remove it.

### Freshness and retention

A value stays fresh while its age is less than `StaleTime` and no invalidation or terminal error has occurred since the last success. Time passing alone triggers no render or request.

A stale value can remain in the cache. The retention period starts after the last subscriber leaves and the entry has no active read. Standalone reads and `SetData` also use `GcTime` for unused entries.

### Concurrent operations

Concurrent reads for an equal key share a request. A caller joins a pending refresh even when the cached value is fresh under its own settings. The first caller supplies the initial function. If that caller cancels during backoff, a retry uses a remaining caller's function or a current subscriber's function.

Invalidations during a pending read mark its response stale. The response can satisfy the original callers. If the key stays active, the client combines those invalidations into one follow-up read. If the last subscriber leaves first, the key stays stale without that extra request.

A pre-canceled token stops the call before cache access. Canceling one wait leaves other callers' work intact. When the last subscriber and waiter leave, the client requests cancellation. Canceling an invalidation wait does not undo the invalidation.

### Session changes

On logout or an account switch, remove the authenticated views and call `Clear()` before displaying the next account. If a scope displays several tenants at once, include the tenant ID in each relevant key.

After a clear, a mounted selection has no data, error, or pending request. It is stale. A new selection or an explicit refresh on the current result can start another read. A result captured before the clear cannot restart work.

## Mutations

`QueryComponentBase` provides these protected methods. Each call creates a handle and runs its configuration once. Keep one handle per form or action so renders preserve pending and error state.

```csharp
MutationResult<TInput> UseMutation<TInput>(
	Func<TInput, CancellationToken, Task> execute,
	Action<MutationOptions<TInput>>? configure = null)

MutationResult<TInput, TResult> UseMutation<TInput, TResult>(
	Func<TInput, CancellationToken, Task<TResult>> execute,
	Action<MutationOptions<TInput>>? configure = null)

MutationResult<TInput, TResult> UseMutationWithCacheUpdate<TInput, TResult>(
	Func<TInput, CancellationToken, Task<TResult>> execute,
	Func<TInput, QueryKey<TResult>> resultKey,
	Action<MutationOptions<TInput>>? configure = null)
```

| Service result | Handle and method |
| --- | --- |
| `Task` | `MutationResult<TInput>` exposes `Task ExecuteAsync(TInput input, CancellationToken cancellationToken = default)`. See [remove a favorite](blazor-examples.md#remove-a-favorite). |
| `Task<TResult>` | `MutationResult<TInput, TResult>` exposes `Task<TResult> ExecuteAsync(TInput input, CancellationToken cancellationToken = default)`. See [rename a user](blazor-examples.md#rename-a-user). |

Both mutation types support the same options. Each method returns the same `MutationOptions<TInput>` for chaining.

- `Invalidate(QueryTarget target)` marks a fixed key or group stale.
- `InvalidateFor(Func<TInput, QueryTarget> selectTarget)` picks a key or group from the submitted input. The selector runs once before the service call, so navigation cannot redirect the write.

When the server returns a complete value, use `UseMutationWithCacheUpdate`. The client stores the response like `SetData` and skips that key during invalidation, even within a matching group.

**Write order.** The cache uses submission order. A newer successful write that updates or invalidates the key wins, even after eviction. A rejected write leaves the earlier response eligible. `SetData` supersedes pending responses for that key. Each caller still receives its own response. The server controls the order of durable writes.

| Event | Handle and cache behavior |
| --- | --- |
| Submit | The handle sets `IsPending` to true and clears the previous `Error`. A busy handle rejects a second submission with `InvalidOperationException`. Independent handles can run concurrently. |
| Service succeeds | The client invalidates the configured targets. Overlapping targets refresh each active key once. The handle stays pending through those refreshes. A failed refresh leaves the write successful. |
| Service fails or times out while the write token is active | `ExecuteAsync` propagates the exception. The handle stores it in `Error` and sets `IsError`. The client leaves cached values and their freshness unchanged. |
| Navigate away | The write can finish and refresh its targets in the same session. |
| Cancel before submission | The service never runs. Cancellation throws `OperationCanceledException` without setting `IsError`. |
| Cancel while the service call is pending | The client requests cancellation and invalidates the targets, including the result key, in the same session. The server can still commit the write. |
| Cancel while refreshing lists | The caller stops waiting. The confirmed response stays cached and shared refreshes continue. |
| Clear the client | Pending callers receive cancellation. The client ignores old-session completions and invalidations. |

A cancellation callback registered by a service can throw when a cache update supersedes a pending read. The client applies the update and invalidations, then awaits active refreshes before reporting callback errors as an `AggregateException`. This leaves the handle's `IsError` false. Clearing the session while the handle is pending cancels the wait.

Await `ExecuteAsync` in the event handler. If the form stays visible, catch `OperationCanceledException` so the handler can finish normally and Blazor can render the enabled controls.

The server can finish a write after a timeout or after the cancellation refresh. If the app later confirms the write, invalidate the affected targets.

## Acceptance scenarios

The [verification guide](implementation-handoff.md) maps the cache, renderer, mutation, and package checks to their tests.
