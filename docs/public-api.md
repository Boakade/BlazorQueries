# DotNetBlazorQuery 1.0 public API

This is the proposed contract for the [1.0 plan](v1.0.md). Signatures omit method bodies. The [Blazor examples](blazor-examples.md) follow one user directory through browsing, editing, and recovery from failed requests.

Register the client once and place the base class in the pages folder's imports. Declare the query where you display its result. This is a complete interactive page.

```razor
@page "/users"
@inject IUserApi Api

@{
    var users = UseQuery(UserQueries.All, Api.GetAllAsync);
}

@if (users.IsLoading)
{
    <p>Loading users…</p>
}
@if (users.TryGetData(out var rows))
{
    <p>@rows.Length users</p>
}
@if (users.IsError)
{
    <button @onclick="users.RefetchAsync">Retry</button>
}
```

Razor creates the local variable again on each render. The component base keeps the subscription for the same key. A route parameter works the same way. The service receives the argument captured in the selected key.

```razor
@{
    var user = UseQuery(UserQueries.ById(Id), Api.GetByIdAsync);
}
```

The same call works in a [code-behind property](blazor-examples.md#user-details). The property recalculates the key whenever the markup reads it. Caching this property with `??=` would pin the first ID.

```csharp
private QueryResult<UserDto> Profile =>
    UseQuery(UserQueries.ById(Id), Api.GetByIdAsync);
```

## Registration

The proposed namespace and package are `DotNetBlazorQuery`. In `Program.cs` register the query client alongside your existing API services.

```csharp
builder.Services.AddBlazorQuery();
```

In the folder that contains the pages, such as `Components/Pages/_Imports.razor`, add the following directives.

```razor
@using DotNetBlazorQuery
@inherits QueryComponentBase
```

The default applies to Razor components in that folder and below. Keep it local to avoid changing layouts and other unrelated components. A component can supply its own `@inherits`. If that base cannot derive from `QueryComponentBase`, inject `IQueryClient` for imperative operations. Live `UseQuery` calls require the query base.

See [Blazor component inheritance](https://learn.microsoft.com/en-us/aspnet/core/blazor/components/?view=aspnetcore-10.0#specify-a-base-class) and [the Razor compiler's import rules](https://github.com/dotnet/razor/blob/main/src/Compiler/Microsoft.CodeAnalysis.Razor.Compiler/src/Language/DefaultRazorIntermediateNodeLoweringPhase.cs#L203-L232).

Register the client once in each host that renders queries. The extension registers a scoped `IQueryClient`. Each server circuit gets its own cache. The browser client keeps its cache for its application lifetime unless cleared.

```csharp
public static IServiceCollection AddBlazorQuery(
    this IServiceCollection services,
    Action<BlazorQueryOptions>? configure = null)

public sealed class BlazorQueryOptions
{
    public TimeSpan StaleTime { get; set; }
    public TimeSpan GcTime { get; set; }
    public int RetryCount { get; set; }
}
```

The options class has a public parameterless constructor. The public static extension class is `BlazorQueryServiceCollectionExtensions` in `DotNetBlazorQuery`. Return the original collection. Snapshot configuration on registration. Repeating an unconfigured registration is harmless. Reject a second configured registration with `InvalidOperationException`. Use the host's `TimeProvider` if available and `TimeProvider.System` otherwise.

| Option | Type | Proposed default | Meaning |
| --- | --- | --- | --- |
| `StaleTime` | `TimeSpan` | Zero | A new observer can refresh immediately. |
| `GcTime` | `TimeSpan` | Five minutes | Retain unused entries after the last observer leaves or a standalone read settles. |
| `RetryCount` | `int` | Zero | Extra read attempts after the initial failure. Writes never retry automatically. |

Reject negative values with `ArgumentOutOfRangeException` during registration or when applying a query override. Positive retry counts apply to failed reads with exponential delays of 1, 2, 4 seconds and so on, capped at 30 seconds. Never retry cancellation. Leave retry count at zero when the HTTP client already retries.

Prerendered and interactive hosts can have separate scopes. This draft makes no promise of transferring results between them. Browser persistence, cross-tab updates, infinite scrolling, and automatic focus or reconnect refresh are separate proposals.

## Typed query keys

A key identifies cached data and its result type. The component supplies an ordinary async function. No injectable query catalog is required. These are the public constructors.

```csharp
QueryKey<T>(string name)
QueryKey<TArg, T>(string name, TArg argument) where TArg : notnull
QueryGroup(string name)
```

`QueryKey<TArg, T>` derives from `QueryKey<T>` and exposes a get-only `TArg Argument`. Keys and groups derive from `QueryTarget`, a public abstract class with a private protected constructor and a get-only `string Name`. Seal the group and two-parameter key. Restrict further derivation of the one-parameter key to the library by contract. Reject null names and arguments with `ArgumentNullException` and blank names with `ArgumentException`. A group matches all keys with that exact name across types and arguments. A group can only be invalidated. A result can be a reference type, a value type, or nullable.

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

Within one client, equal keys share data regardless of which component created them. Compare the name ordinally, the result and argument types, and the argument by `EqualityComparer<TArg>.Default`. A key without an argument is distinct from one with an argument. Recreating an equal key leaves its subscription intact. Implement value equality and matching hash codes, including comparisons through the base type. Use immutable arguments and include every input affecting the result. Arrays use reference equality by default. Prefer records with value-equal members. All fetchers for one key must describe the same read.

## Observing a query

`QueryComponentBase` is a public abstract class deriving from `ComponentBase` with a protected parameterless constructor. It exposes the following protected members and the [mutation helpers](#mutations).

```csharp
IQueryClient QueryClient { get; }

QueryResult<T> UseQuery<T>(
    QueryKey<T> key,
    Func<CancellationToken, Task<T>> fetch,
    QueryOptions? options = null)

QueryResult<T> UseQuery<TArg, T>(
    QueryKey<TArg, T> key,
    Func<TArg, CancellationToken, Task<T>> fetch,
    QueryOptions? options = null) where TArg : notnull
```

| Situation | Component code |
| --- | --- |
| Fixed list | `UseQuery(UserQueries.All, Api.GetAllAsync)` |
| Fixed user | `UseQuery(UserQueries.ById(42), ct => Api.GetByIdAsync(42, ct))` |
| Changing route | `UseQuery(UserQueries.ById(Id), Api.GetByIdAsync)` |
| Read a cached profile without fetching | `QueryClient.GetData(UserQueries.ById(Id))` |
| Explicit refresh | `@onclick="user.RefetchAsync"` |
| Invalidate all searches | `await QueryClient.InvalidateAsync(UserQueries.Searches)` |

Use `@{ var user = UseQuery(...); }` in the component's own markup. A [Razor code block](https://learn.microsoft.com/en-us/aspnet/core/mvc/views/razor?view=aspnetcore-10.0#razor-code-blocks) puts the local in scope for subsequent markup. Bind a button to `user.RefetchAsync` directly, or capture the local in an event lambda. A separate `@code` method can take the result as an argument. For a single read, use `QueryClient.GetData` to inspect the cache or `QueryClient.FetchAsync` to fetch when needed.

### Component lifecycle

Use the component's own markup to establish interest. A property and a local follow the same rules. A handler can use an already displayed result, for example `await Profile.RefetchAsync()`. Reading a getter alone never starts I/O. Use the client for a new key in a handler. Calling `UseQuery` inside deferred child content rendered by another component is outside the contract. Move that read to the owner or a child that declares its own query.

- **During render**, return the current cached result and record interest in its key. An uncached read shows initial loading immediately. Defer starting the fetch, publishing cache changes, and requesting another render until the interactive render completes.
- **After render**, reconcile the keys the component read. Subscribe to newly used keys and release those no longer present. Recheck cached state when subscribing so a change between reading and subscribing cannot be missed. Start or join a read on first attachment when the key lacks fresh data. A fetch failure remains visible until retry or another refresh trigger.
- **Repeated reads** of an equal key in one component reuse an observer. A new lambda, options instance, render, or call order never creates another subscription or refetch by itself. Require equivalent fetchers for the same key. If the component supplies conflicting options for the same key in one render, throw `InvalidOperationException` naming the query. Separate components can use different freshness settings.
- **Changing inputs** produce a new key on the next render. Capture the key's argument for the entire request, including retries. Prefer the two-argument fetcher for a changing ID. Late responses for the old key cannot replace the new selection.
- **Conditional reads** are allowed. When a branch disappears, detach its keys after the render unless another part of the component still reads them. Other components keep their subscriptions. Render a dependent read inside the branch where its input exists. No null key or placeholder ID is needed.
- **Notifications and disposal.** Dispatch external changes with `InvokeAsync` and coalesce render requests. A component that renders no queries releases all its observers. Disposal releases any remaining observers and ignores queued work. The cache must release component delegates on detach.

The proposed timing starts automatic reads after interactive rendering begins. During prerendering, cached values or loading markup can appear. Blazor [skips after-render callbacks while prerendering](https://learn.microsoft.com/en-us/aspnet/core/blazor/components/lifecycle?view=aspnetcore-10.0#after-component-render-onafterrenderasync). A page that needs data in its initial server HTML should explicitly await `QueryClient.FetchAsync` in the appropriate lifecycle method. The base owns subscription cleanup through `IDisposable.Dispose()` and a protected virtual `void Dispose(bool disposing)`. Call the base implementation when overriding `Dispose(bool)` or `OnAfterRender(bool)`. A component implementing `IAsyncDisposable` must also call `Dispose()` during async cleanup because [Blazor favors async disposal](https://learn.microsoft.com/en-us/aspnet/core/blazor/components/component-disposal?view=aspnetcore-10.0).

`QueryOptions` is a public sealed class with a public parameterless constructor and two public init-only properties. `TimeSpan? StaleTime` overrides the global freshness window for this observer. `bool KeepPreviousData` defaults to false. When enabled, a single paged query may display the previous successful rows while changing arguments. Limit this option to one paged query per component. Only reuse the last real success when both selections opted in, share the name and types, and differ only in argument. Keep the placeholder through rerenders while pending. Clear it on failure, branch removal, ambiguous pairing, or `Clear()`. Recreate the component with `@key` whenever the tenant or filter changes. Separate independent pagers into keyed components. The [search example](blazor-examples.md#search-and-paging) resets the component when the search term changes.

### QueryResult<T>

The library creates this public sealed class. Properties are get-only. Treat the returned value as the current render’s view for one immutable key. Read again on each render. `RefetchAsync` stays bound to that key. Never use an old result to switch an observer back to an earlier route.

| Member | Contract |
| --- | --- |
| `T? Data` | Current display value, or `default` when absent. |
| `bool HasData`, `bool TryGetData([MaybeNullWhen(false)] out T value)` | Distinguish absence from a successful null, zero, or false. Include displayed placeholder data. |
| `Exception? Error`, `bool IsError` | Latest terminal failure for the selected key. A new attempt clears the failure. |
| `bool IsFetching` | A read is scheduled for this render, in flight, or waiting to retry. |
| `bool IsLoading` | `IsFetching && !HasData`. |
| `bool IsStale` | The selected key lacks a fresh value for this observer. |
| `bool IsPlaceholderData` | Data belongs to the previous argument. Never write it to the new key. |
| `DateTimeOffset? UpdatedAt` | Last successful write for the selected key, or null. |
| `Task RefetchAsync()` | Force a read, joining any pending read for this key. Report failure through `Error` so the method can be a button handler. |

| Visible situation | HasData | IsLoading | IsFetching | IsError | IsPlaceholderData |
| --- | --- | --- | --- | --- | --- |
| Initial request | No | Yes | Yes | No | No |
| First request failed | No | No | No | Yes | No |
| Loaded, including an empty result | Yes | No | No | No | No |
| Refreshing the same key | Yes | No | Yes | No | No |
| Refresh failed, even repeatedly | Yes | No | No | Yes | No |
| Loading a new page with previous rows | Yes | No | Yes | No | Yes |

When a page change fails, discard the placeholder and show the new key's error. Returning to the old page can still use its cache. A failed refresh of the same key retains the last success and marks it stale.

## IQueryClient

This public interface supports imperative operations. The package owns the scoped implementation. Consume it through DI. Third-party implementations are outside 1.0. All methods reject null keys, targets and delegates with `ArgumentNullException`.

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

| Operation | Observable behavior |
| --- | --- |
| Fetch | Return a fresh value using the global stale time, or join or start a read. Throw the final fetch error to the caller. |
| Prefetch | Same freshness and sharing rules. Store a success. Suppress fetch failures so speculative navigation stays usable. A later mount can retry. |
| GetData | Return the last successful value for this exact key, including stale data, or `default(T)` if absent. |
| TryGetData | Return true and the same value when present, even for a cached null, zero or false. On a miss return false and set the output to `default(T)`. |
| SetData | Insert or replace one typed value, stamp it with the current time and clear errors and invalidation, and notify observers. An older read or cancellation cannot overwrite it. |
| Invalidate | Mark an exact query or an entire group stale regardless of stale time. Refresh observed entries and leave unobserved entries stale. Await the active refreshes. Report read failures on query results. |
| Clear | Drop all entries and placeholders. Detach outstanding work so its result cannot repopulate this client. Reset existing bindings. Resume reads on explicit refetch, new binding, or changed selection. |

A success is fresh if its age is strictly less than the applicable stale time and no invalidation or terminal error has followed it. Zero makes even a just-written result stale. Evaluate freshness on access. Time passing alone schedules neither a render nor a fetch. Attaching a stale observer, changing to a stale key, explicit invalidation, and manual refresh can all trigger reads. Concurrent reads for the same key share one operation. Observers can have different freshness windows.

### Cache-only reads

```csharp
UserDto? user = QueryClient.GetData(UserQueries.ById(id));
```

Both lookups are synchronous. They never start or wait for a request, subscribe, create an entry, update timestamps, extend retention or return a component's placeholder. An initial request with no value is a miss. During a refresh or after a refresh failure, return the last successful value. After eviction or `Clear()`, the key is absent.

The key determines `T`. For `QueryKey<int>`, `GetData` returns an `int` and a miss returns `0`. For `QueryKey<UserDto>`, a miss returns `null`. Use [`TryGetData` when presence matters](blazor-examples.md#cache-only-read). Groups cannot be read.

### Concurrent operations

The first requester supplies the running fetcher. Subsequent automatic refreshes use an attached observer's current fetcher. If invalidation arrives during a read, coalesce invalidations during that attempt into one subsequent read. The earlier response may satisfy its original callers but cannot mark the entry fresh. Await the subsequent attempt for active entries. If the entry becomes inactive first, leave it stale and complete the invalidation without another request.

Check caller tokens before touching the cache. A canceled caller receives `OperationCanceledException`, including on prefetch. Canceling a wait leaves other consumers' work intact. Once the last consumer leaves, request cancellation of unused reads. Standalone fetch and prefetch count as consumers until they settle or are canceled. Treat a service timeout as a read failure when the library's operation token was not canceled.

Once unused, evict the entry after `GcTime`, including entries created by `SetData`. Use zero for immediate removal after the last consumer leaves. A read superseded by `SetData` returns the newer value to remaining fetch waiters. Discard its late completion. Cancellation alone never becomes a query error. Restore the last settled state if an attempt is canceled without a replacement.

### Session changes

After `Clear()`, a mounted selection with no new value has no data, no error, no pending request and `IsStale == true`. A result from before the clear cannot restart work in the new session. An obsolete `RefetchAsync` delegate from a detached selection returns a completed task.

On logout or tenant switch, remove authenticated views and call `Clear()` before displaying the next account. Include a tenant identifier in the argument if one scope displays multiple tenants.

| Event | What the caller observes | What happens to a submitted write |
| --- | --- | --- |
| Navigate away or dispose a component | The UI stops receiving notifications. The awaiting code can still receive the result. | The write continues. Configured cache updates still apply in this session. |
| Cancel a write with its token | If cancellation wins, the task completes as canceled. | Request cancellation. Invalidate declared targets in the same session if the service was already invoked. |
| Call `Clear()` | Pending reads and writes complete as canceled for local callers. | Request cancellation. Discard all old-session completions and follow-up invalidations, even if the server finishes the operation. |

Cancellation cannot reverse a server commit. After a session change, load the new session's data independently.

## Mutations

The following protected methods belong to `QueryComponentBase`. Keep one handle per form or action. The [form examples](blazor-examples.md#rename-a-user) use a lazy [C# 14 field-backed property](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/keywords/field) so unrelated renders retain pending and error state. Earlier C# versions can use a nullable backing field and `??=`. A handle stores local execution state and has no component subscription. Await `ExecuteAsync` directly in a Blazor event handler. Blazor renders when the handler yields and when it completes. If a handler runs extra asynchronous steps, intermediate renders remain the component's responsibility. Other components observing updated data receive notifications through their own subscriptions.

```csharp
MutationResult<TInput> UseMutation<TInput>(
    Func<TInput, CancellationToken, Task> execute,
    Action<MutationOptions<TInput>>? configure = null)

MutationResult<TInput, TResult> UseMutation<TInput, TResult>(
    Func<TInput, CancellationToken, Task<TResult>> execute,
    Action<MutationOptions<TInput>>? configure = null)
```

Both mutation handles are public sealed classes created by the library. They expose get-only properties `bool IsPending`, `Exception? Error`, and `bool IsError`. Choose the handle that matches the API method's return type. A delete that returns HTTP 204 needs no dummy result.

| Handle | Method |
| --- | --- |
| `MutationResult<TInput>` | `Task ExecuteAsync(TInput input, CancellationToken cancellationToken = default)` |
| `MutationResult<TInput, TResult>` | `Task<TResult> ExecuteAsync(TInput input, CancellationToken cancellationToken = default)` |

The caller gets the server result or the original exception. A failed write also sets `Error`. Cancellation throws `OperationCanceledException` without setting `IsError`. A subsequent call clears the previous error. A second call on a busy handle throws `InvalidOperationException`. Independent handles can run concurrently. Leaving a page detaches the UI and lets a submitted write finish. Cancellation cannot guarantee that the server undid a write.

`MutationOptions<TInput>` is a public sealed class created by the library. Its only public method is `MutationOptions<TInput> Invalidate(QueryTarget target)`. Return the same instance for chaining. Run configuration once per handle. Recreate the form with `@key` if its targets depend on a changing ID.

1. Reject a pre-canceled call before invoking the service. Invoke the service exactly once for an accepted submission.
2. On success, invalidate the configured targets. Merge overlaps so each active key refreshes once. Keep `IsPending` true through those refreshes. A refresh failure appears on its query and leaves the write successful.
3. On ordinary failure, retain existing cached values and surface the write error. On cancellation after submission, follow the [cancellation rules](#iqueryclient). Clearing always takes precedence.

For a simple save without a handle, await the application service in a Blazor event handler, then call `QueryClient.SetData` with the returned value or await `QueryClient.InvalidateAsync`. The application owns cancellation and session checks around its own service calls.

## Acceptance scenarios

- Apply the base in the pages folder. A nested page can call `UseQuery` directly and a layout outside that folder keeps its own base.
- Create equal keys in two components. Both share one cache entry. Retrying a read always uses its original argument.
- Open two components for user 42 during a slow read. Close one. The other gets one result from one request.
- Navigate from user 42 to 43 and deliver 42 last. Only 43 can appear under the new route.
- Reapply the same parameter and rerender repeatedly with zero stale time. No additional request starts, even after a failure.
- Reverse the order of two reads, then hide one and finally both. Results stay attached to their keys. Only unused observers detach.
- Render a page with a cold cache. Show loading during prerender, start one read after the interactive render, and display its result.
- Change page inside a local event. The selected key follows the new page without an explicit update call.
- Change a user's team in the cache. The dependent selection changes automatically.
- Dispose a component with queued notifications. Its callbacks cannot render the removed component.
- Read a missing profile and a profile with a pending first load. Both return null immediately. Repeated lookups start zero requests, add zero observers and leave the eviction deadline unchanged.
- Store zero, false and a successful null. `GetData` returns each value. `TryGetData` distinguishes each hit from a miss.
- During and after a failed refresh, both cache lookups return the previous success. A new page showing placeholder rows still has a cache miss for its own key. Eviction and `Clear()` remove the value.
- Fail two consecutive refreshes. The last successful data and a retry action remain visible together.
- Invalidate a fresh group while one page is loading. Its active page refreshes once after the pending read. Inactive pages wait.
- Submit the same form twice while saving. Call the service once. Refresh each overlapping target once. Preserve the successful save if a refresh fails.
- Clear the client during a pending read. Its late result cannot appear in the next account.

These are proposed acceptance criteria. No runtime behavior has been implemented or verified.
