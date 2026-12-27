# Typed cache reads

A developer can show a cached profile without loading it, distinguish a missing count from zero, or explicitly request data.

## Sub-features

- `cache-lookup` uses `GetData` and `TryGetData` with typed keys.
- `cache-fetch` uses `FetchAsync` for an explicit read.
- `cache-types` rejects groups as data keys and assignments with the wrong result type.
- `cache-isolation` checks independent scopes and clearing.

## How to get to it (user POV)

Use the [cache-only snippets](../../../../docs/blazor-examples.md#cache-only-read) for a recent profile and unread badge. Use `UnreadSnapshot.razor` for “Check unread messages”. A service can resolve `IQueryClient` through dependency injection.

## Driving it with verify.ps1

Preconditions: Run the doctor for the selected mode. Runtime checks need a trusted local implementation DLL with registration, keys and client operations.

- **Compile lookups.** Run `pwsh -NoProfile -File $verify`. Require `RecentUserLink.razor`, `UnreadBadge.razor` and `UnreadSnapshot.razor` in the transcript and a clean compile.
- **Prove invalid calls fail.** Inspect `Invalid.cs` and `reject.log` from the same drive. Lines 6 and 8 must reject group reads and writes with CS0411 or CS1503. Line 7 must reject assigning a profile to a string with CS0029 or CS0266. Require a nonzero rejection build exit and a successful overall drive.
- **Read real values.** Run `pwsh -NoProfile -File $verify -Assembly $dll -ClientOnly`. Inspect `cache.log` for an absent and pending profile, one fetch, an equal-key hit, isolation in the second scope, missing and cached zero, cached null and cleared entries. Require exit 0.

## Gotchas

The contract build uses nonfunctional declarations. It cannot prove data storage, freshness, eviction or I/O. The runtime consumer uses only public methods and a delayed application fetcher. It needs no server seed. Missing implementation is a blocker for this path.
