# DotNetBlazorQuery implementation handoff

Start on `0.1.0`, branched from `main`. The first task is to prove the proposed `UseQuery` lifecycle on Blazor WebAssembly and Interactive Server. The repository starts with design documents. There is no library project or published package. Treat `0.1.0` as the starting development branch. The [1.0 proposal](v1.0.md) defines the eventual release.

## What the page author writes

Register `AddBlazorQuery()` once per host and put `@inherits QueryComponentBase` in the pages folder's `_Imports.razor`. Preserve both the [code-behind property](blazor-examples.md#user-details) and the [Razor local](blazor-examples.md#directory).

```csharp
private QueryResult<UserDto> Profile =>
    UseQuery(UserQueries.ById(Id), Api.GetByIdAsync);
```

Reading this property repeatedly must reuse the observation for the same key. A new route ID must select a new key. Avoid per-page initialization overrides, result fields, manual disposal and wrapper components.

## First change on 0.1.0

1. In `experiments/Renderer/`, create small .NET 10 standalone WebAssembly and Interactive Server hosts that share a profile component and a controllable service. Keep the experimental adapter private. Use the [example DTOs and service signatures](blazor-examples.md#shared-application-types).
2. Give the service a request log and a way to complete, reject or hold a request by ID. Allow a late response even after cancellation. Record renders, subscriptions and detachments by component and key. Start with a plain Blazor control page for comparison.
3. Exercise both query styles using supported Blazor APIs. Follow the [lifecycle contract](public-api.md#component-lifecycle). The getter reads state. Automatic requests start after interactive rendering. Recheck for changes between the read and subscription.
4. Drive the scenarios below in both hosts. Record the observed UI, request counts and remaining observers. Include the reproduction steps and test commands with the change.

| Scenario | Required result |
| --- | --- |
| Render the same profile several times in markup and rerender the parent 100 times at zero stale time | One initial request, one observer for that component and key, zero additional requests. |
| Open the same profile in two components and close one before completion | One shared request. The remaining component receives the result. |
| Hold user 42, navigate to 43, finish 43 and then release 42 | Only 43 appears after the route changes. A retry receives 43. |
| Reorder two reads, hide one branch and then remove both | Only the visible keys remain observed. A handler reading an old result cannot revive a hidden branch. |
| Delay server render acknowledgements and change the selection twice | The final selection remains subscribed. Earlier renders leave no observers behind. |
| Fail two refreshes after loading successfully | Keep the last successful value and show Retry. No automatic retry loop. |
| Prerender, activate, then dispose with work still pending | No automatic prerender request, one interactive request, zero observers owned by the disposed component and no late render. |

**Review point.** Demonstrate the interaction before expanding the library. If the renderer cannot reliably separate one render's reads from another's, retain the smallest failing example and propose a contract change. Do not rely on private renderer fields or silently add setup to every page.

## Next change after lifecycle review

Build the scoped client in `src/DotNetBlazorQuery/` with tests in `tests/Client/`. Use the [IQueryClient contract](public-api.md#iqueryclient) for signatures and the [NuGet requirements](v1.0.md#nuget-contract) for project dependencies. Keep the cache independent of component lifetimes.

Start with typed key equality and a single lookup shared by `GetData` and `TryGetData`. Track whether a value exists independently of its contents. Test the [cache-only example](blazor-examples.md#cache-only-read) with a controllable clock.

| Cache state | `GetData` | `TryGetData` |
| --- | --- | --- |
| Missing profile or first load pending | `null` | `false` |
| Stored nullable result equal to null | `null` | `true` |
| Missing unread count | `0` | `false` |
| Stored unread count equal to zero | `0` | `true` |
| Stale, refreshing or failed refresh with a prior value | Last success | `true` |
| New key with only a component placeholder | `default(T)` | `false` |
| Evicted or cleared entry | `default(T)` | `false` |

Verify that repeated lookups leave request counts, subscriptions and eviction deadlines unchanged. Then cover concurrent reads, invalidation during a read, cancellation, late responses after `SetData` or `Clear`, and isolation between two server scopes.

## Remaining sequence

Follow the [implementation plan](v1.0.md#implementation-plan) after the client tests pass. Integrate the adapter, add mutations, then validate the packed NuGet in fresh consumer apps. Keep [optimistic rollback](optimistic-updates.md) outside 1.0. No publication is part of this handoff.
