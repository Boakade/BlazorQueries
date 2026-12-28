# Cache defaults

| Option | Default | What happens |
| --- | --- | --- |
| `StaleTime` | Zero | A new subscriber can refresh cached data immediately. |
| `GcTime` | Five minutes | An unused entry expires after the last subscriber leaves and all reads finish. |
| `RetryCount` | Zero | Reads fail on the first error. Mutations never retry automatically. |

## Keep data fresh for a minute

In `Program.cs`, [register the client](public-api.md#registration) with a freshness window.

```csharp
builder.Services.AddBlazorQueries(options =>
{
	options.StaleTime = TimeSpan.FromMinutes(1);
});
```

To set the window for one query, pass [query options](public-api.md#query-options) to `UseQuery`.

| Action | Result |
| --- | --- |
| Open a page with an empty cache | One request |
| Open a second component with the same key during that request | Both share the request |
| Revisit after 20 seconds | Cached data, no request |
| Stay on the page past one minute | No request |
| Revisit after two minutes | Cached data while a new request runs |
| Call `RefetchAsync()` | Start a request or join one in progress |

Rerendering, window focus, and reconnecting don't trigger a fetch. [Cache-only reads](blazor-examples.md#cache-only-read) don't extend the eviction timer.

## After a failure

Check `IsLoading` for the first load and `IsFetching` for any read. If a refresh fails, show the cached data alongside a retry button. Both `HasData` and `IsError` can be true.

[Configured retries](public-api.md#registration) start after one second. The delay doubles up to 30 seconds.

## After a write

[Invalidate a list](quick-start.md#query-and-remove-favorites) to refresh active subscribers. Inactive lists stay stale until the next read. If the server returns the saved value, [update the cache directly](blazor-examples.md#rename-a-user).

## After a session change

Each Interactive Server circuit or standalone WebAssembly app has its own cache. A full reload starts a new one. [Clear the cache](public-api.md#session-changes) when the user signs out or switches accounts.
