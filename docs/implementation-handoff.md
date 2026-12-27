# Verify changes to FeralBool.BlazorQuery

Use this guide when a change affects the [public API](public-api.md), rendering, or packaging. For application code, start with the [Blazor examples](blazor-examples.md). The [1.0 design](v1.0.md#implementation-plan) explains the original milestones.

## Build the library and run the tests

1. Follow the [contributor checks](../CONTRIBUTING.md#check-your-changes) from the repository root.
2. Run the [HTTP probe](../samples/ClientProbe/Program.cs) included in those checks. Confirm that 100 concurrent reads of a cold key receive the same value from one request.
3. Check the second scope. It must start empty and stay empty after the probe clears it and releases a late response.

## Check the cache

Use the [client tests](../tests/Client/) to check key equality, retries, cancellation, retention, and invalidation. For cache-only reads, compare these cases with [CacheTests.cs](../tests/Client/CacheTests.cs).

| Entry | `GetData` | Client `TryGetData` |
| --- | --- | --- |
| Missing profile or first load pending | `null` | `false` |
| Stored nullable result equal to null | `null` | `true` |
| Missing unread count | `0` | `false` |
| Stored count equal to zero | `0` | `true` |
| Stale, refreshing, or failed refresh after a success | Last success | `true` |
| New page with only a component placeholder | `default(T)` | `false` |
| Evicted or cleared entry | `default(T)` | `false` |

Confirm that repeated lookups leave request counts, subscriptions, and eviction deadlines unchanged. Cancel one caller during a shared request. Repeat during retry backoff with the first caller leaving. The remaining caller must receive the result. Replace a pending value with `SetData` and check that a late response cannot overwrite it.

## Check both Blazor hosts

Run the [directory browser checks](../samples/Directory/README.md#run-the-checks) on Interactive Server and standalone WebAssembly. Compare the UI, service calls, and active subscriptions with the [controlled lifecycle checks](../samples/Directory/README.md#controlled-lifecycle-checks).

| Action | Expected result |
| --- | --- |
| Load a profile and rerender the parent 100 times at zero stale time. | The component keeps one subscription and sends no additional request. |
| Open the same profile twice and close one panel before completion. | The remaining panel receives the shared response. |
| Hold user 42, navigate to 43, then release 42 last. | Only 43 appears under the new route. A retry uses 43. |
| Reorder two reads, hide one branch, then hide both. | Only visible keys stay active. A handler cannot revive a hidden branch. |
| Delay server acknowledgements and change the selection twice. | Only the final selection remains subscribed. |
| Fail two refreshes after a successful load. | The last value and **Retry** stay visible. There is no automatic retry loop. |
| Prerender on the server, activate, then dispose during the request. | The first request starts after activation. Disposal leaves no subscription or late render. |

For changes to the render boundary, repeat the [suppression, failure, disposal, and reconnect cases](../samples/Directory/README.md#render-suppression-errors-and-disposal). Compare failures with the [renderer tests](../tests/Components/LifecycleTests.cs).

## Check navigation and writes

1. Follow the [directory walkthrough](../samples/Directory/README.md#try-the-directory). Check the [hover, focus and navigation matrix](v1.0.0-preview.md#1-check-request-counts-and-lifecycle-behavior) on both hosts. Expect 3, 2, 1 and 2 sequential requests in table order. Overlapping calls always share one request. A one-time zero override should refresh a fresh profile without changing the next call's policy.
2. Pause a page change. The previous rows should remain visible. Change the search term and confirm that the old rows disappear.
3. Run the [write scenarios](../samples/Directory/README.md#try-writes-and-invalidation). Check that a double submission sends one write. Overlapping targets should refresh each active key once after an idle start.
4. Test a rejected rename and a successful rename followed by a failed refresh. Only the rejected write should show a save error.
5. Submit a rename for 42 and navigate to 43. Reopening 42 should use the returned profile without another read, even when a matching group is invalidated. Profile 43 should stay unchanged.
6. Check [write ordering and cancellation](../tests/Mutations/CacheUpdateTests.cs). Complete an older save last. The newer successful update must survive. Repeat with a later rejection, which should leave the earlier response eligible. A cleared session must ignore late completions.

## Check the local package

Run the [package checks](../tests/PackageConsumers/README.md) with fresh consumer apps. Keep the validation directory printed by the script.

- Inspect the package, symbols and dependencies. Compare [preview additions](../src/FeralBool.BlazorQuery/PublicAPI.Unshipped.txt) with the [shipped signatures](../src/FeralBool.BlazorQuery/PublicAPI.Shipped.txt).
- Check the [example mappings](../tests/PackageConsumers/Examples.ps1) when changing Markdown headings or code fences. The compiler must reject a wrong result type and group arguments to `GetData` and `SetData`.
- Confirm that Interactive Server and trimmed WebAssembly use the same package. Check a cold profile load for one request and compare JavaScript requests with the plain app.
- Verify that two server circuits can display different results for the same key.

The checks leave the package local. See the [publication prerequisites](../tests/PackageConsumers/README.md#before-publication) before preparing a release.
