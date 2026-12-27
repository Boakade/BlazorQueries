# Important defaults

You open a profile, go back to the directory, then open the same profile again. Why can you see the name immediately and still get another request?

**Freshness** controls when BlazorQueries can reuse a value without fetching it again. **Retention** controls how long an unused value stays in memory. A stale profile can still appear while the next request runs.

## When does a query fetch?

By default, `StaleTime` is zero. A new component that subscribes to an existing key can refresh the data immediately. Rerendering the same component with the same key doesn't start another request. Time passing alone doesn't fetch anything.

The [repository page](quick-start.md#show-the-repository) sets `StaleTime` to one minute. Here's what happens within one client scope.

| Action | What you see | New requests |
| --- | --- | --- |
| Open the page with an empty cache | Loading, then the counts | 1 |
| Open a second copy while the first request runs | Both copies show the same result | 0 |
| Leave and return after 20 seconds | Cached counts | 0 |
| Stay on the page past one minute | The same counts | 0 |
| Leave and return after two minutes | Cached counts while they refresh | 1 |
| Select **Refresh** after the request finishes | The counts stay visible during the request | 1 |

A call or component can override the freshness window on a [query definition](public-api.md#query-options). The definition takes precedence over the client default. Invalidating a key marks it stale even if its freshness window hasn't expired.

## How long does the cache keep data?

`GcTime` defaults to five minutes. The timer starts when the last subscriber leaves and no read is running. After eviction, the next visit starts without cached data. A [cache-only read](blazor-examples.md#cache-only-read) doesn't restart the timer.

Interactive Server gives each circuit its own cache. Standalone WebAssembly keeps the cache in the running app. A full reload starts a new app or circuit. On an account change, [clear the previous session](public-api.md#session-changes).

## What happens when a request fails?

`RetryCount` defaults to zero. If you [configure retries](public-api.md#registration), the first retry waits one second. The delay doubles up to 30 seconds. Mutations never retry automatically.

Check `IsLoading` for a first load and `IsFetching` for any pending read. After a failed refresh, `HasData` and `IsError` can both be true. Keep the last successful result on screen and offer `RefetchAsync`.

## What changes after a write?

A mutation refreshes the targets you specify. In the [rename form](blazor-examples.md#rename-a-user), the server returns the saved profile. BlazorQueries stores it under the submitted ID and refreshes the active lists that show the name. An inactive list stays stale until a later read.

BlazorQueries 1.0 doesn't poll or refresh automatically on window focus or network reconnect. If you need a refresh after reconnecting, call `RefetchAsync` on the active result or invalidate its key. See the [release scope](v1.0.md#release-scope).
