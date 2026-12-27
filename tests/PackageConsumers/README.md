# Validate the local NuGet package

Run these commands from the repository root with the .NET 10 SDK, PowerShell 7.4+, Node.js 24 and Chrome installed. Set `BROWSER_CHANNEL=msedge` to use Edge. Restore needs access to NuGet.org and npm.

```powershell
dotnet build FeralBool.BlazorQuery.slnx -c Release -warnaserror -m:1
dotnet test FeralBool.BlazorQuery.slnx -c Release --no-build -m:1
npm ci --prefix tests/PackageConsumers --ignore-scripts
pwsh -NoProfile -File tests/PackageConsumers/Verify.ps1 -IncludeBaseline
```

The [CI workflow](../../.github/workflows/verify.yml) also drives the [Directory sample](../../samples/Directory/README.md) to cover renderer diagnostics, disconnects and HTTP writes. The workflow has no package upload or publication step.

`-IncludeBaseline` requires the local `v0.1.0` tag. It extracts only the original README and guides, compiles their examples against the candidate in a separate package cache and checks the restored hash. Omit the switch for a current-only run in a shallow checkout. CI runs both sets.

## What a pass means

Each run creates a directory under `.audit/package/`. The script prints its path. The `feed` directory holds the Release NuGet, matching portable symbol package, manifest and SHA-256. [Inspect.ps1](Inspect.ps1) checks the archive contents, dependencies, XML documentation, DLL and PDB identity, source paths and embedded documents.

[Verify.ps1](Verify.ps1) assembles fresh projects from these templates. Run the script instead of building the template projects directly. Each host build uses an empty package directory and an exact local feed mapping for FeralBool.BlazorQuery. The script checks the restored package hash and rejects project references. The only other direct package in the standalone app is the WebAssembly runtime. All publish output stays on disk.

| Build | Browser check |
| --- | --- |
| Plain | One HTTP profile read after interactivity using a standard component |
| Query | Same HTTP service and rendering result using the package. Check prerendering, request count and browser assets |
| Scenarios | Two simultaneous consumers, late navigation results, retries, repeated failures, cache defaults and expiry, conditional reads, paging, writes, invalidation and account changes |

Two live Interactive Server circuits read the same key with different cache contents. The scenario pages use controlled service completions so the browser can release requests in the wrong order. The clock on the cache page advances to the retention boundary without waiting five minutes.

On both hosts, the profile scenario hovers, focuses, opens the link, and reads the same definition once. It then overrides freshness with zero. A rename for 42 finishes on route 43. The test checks that the list refresh fails once, profile 43 stays visible, and reopening 42 shows the returned name without another read.

The WebAssembly projects use [Blazor's supported partial trimming mode](https://learn.microsoft.com/en-us/aspnet/core/blazor/host-and-deploy/configure-trimmer?view=aspnetcore-10.0). The library opts in with `IsTrimmable`. The script rejects an unchanged copy of the input DLL in the linked output. The cold profile test exercises Blazor's injection of the private `Services` property. Removing its linker dependency broke the first query in the trimmed app even though compilation and the unit tests passed.

[Examples.ps1](Examples.ps1) builds the directory guide, 1.0 design examples, API usage examples, and packaged README with warnings as errors. It compiles the README excerpt and the [complete todo component](../../docs/todos.md) against the same HTTP service. The examples supply the application types and imports missing from individual snippets. Declaration-only signature sketches are excluded. The suite also builds the [preview call sites](../../docs/preview-api-review.md#razor-call-sites). The negative build checks six compiler diagnostics at their expected lines, including incompatible definitions, result keys and group lookups. See `examples/reject.log`.

## Relationship to TanStack Query

The following comparisons use TanStack Query commit `2729d877`. The suite uses the Blazor contract for supported behavior.

| Upstream tests | Blazor equivalent |
| --- | --- |
| [Core client](https://github.com/TanStack/query/blob/2729d8771db4a75558ecacb68cbf365fdeea5039/packages/query-core/src/__tests__/queryClient.test.tsx) and [observers](https://github.com/TanStack/query/blob/2729d8771db4a75558ecacb68cbf365fdeea5039/packages/query-core/src/__tests__/queryObserver.test.tsx) | [Client](../Client/) creates isolated scopes, controls time and tests sharing, cancellation, expiration and retries independently of rendering. |
| [React](https://github.com/TanStack/query/blob/2729d8771db4a75558ecacb68cbf365fdeea5039/packages/react-query/src/__tests__/useQuery.test.tsx), [Vue](https://github.com/TanStack/query/blob/2729d8771db4a75558ecacb68cbf365fdeea5039/packages/vue-query/src/__tests__/useQuery.test.ts), [Angular](https://github.com/TanStack/query/blob/2729d8771db4a75558ecacb68cbf365fdeea5039/packages/angular-query/src/__tests__/inject-query.test.ts), [Solid](https://github.com/TanStack/query/blob/2729d8771db4a75558ecacb68cbf365fdeea5039/packages/solid-query/src/__tests__/useQuery.test.tsx) and [Svelte](https://github.com/TanStack/query/blob/2729d8771db4a75558ecacb68cbf365fdeea5039/packages/svelte-query/tests/createQuery/createQuery.svelte.test.ts) | [Components](../Components/) exercises selection changes, cached data, errors and refresh through the Blazor renderer. The browser checks the displayed results. |
| [Lit lifecycle](https://github.com/TanStack/query/blob/2729d8771db4a75558ecacb68cbf365fdeea5039/packages/lit-query/src/__tests__/createQueryController.test.ts) | [Reattachment](../Components/LifecycleTests.Queries.cs) and [disposal](../Components/LifecycleTests.cs) cover hiding, returning, queued renders and late completions. |
| [Mutation observers](https://github.com/TanStack/query/blob/2729d8771db4a75558ecacb68cbf365fdeea5039/packages/query-core/src/__tests__/mutationObserver.test.tsx) | [Mutations](../Mutations/) checks independent handles, duplicate submissions and the distinction between a write failure and a refresh failure. |
| [Type tests](https://github.com/TanStack/query/blob/2729d8771db4a75558ecacb68cbf365fdeea5039/packages/react-query/src/__tests__/useQuery.test-d.tsx) | The actual C# and Razor compilers test inference, nullable flow and prohibited calls against the NuGet. |

The [reviewed baseline](../../src/FeralBool.BlazorQuery/PublicAPI.Shipped.txt) records PR4 signatures. The analyzer treats these signatures as fixed for compatibility checks. Keep the shipped signatures for compatibility with `0.1.0`. Review additions in `PublicAPI.Unshipped.txt` before updating the baseline.

## Transfer measurement

[The browser driver](browser.mjs) alternates five cold contexts per build on each host. It verifies the rendered name, one HTTP request at the service and one call in the UI. It fails on changed JavaScript requests. `network.json` records the script paths, request counts and encoded and decoded resource sizes for each load. The byte comparison sums encoded `/_framework/` response bodies. It excludes HTML, headers, circuit traffic and the test pages. The static WebAssembly server serves the published Brotli files.

### Local baseline for 0.1.0

The Release run used .NET SDK 10.0.203 and Chrome 159.0.8154.113 on Windows. All five pairs on each host gave the same result. Every cold load made one profile request. The JavaScript request lists matched.

| Host | Plain bytes | Query bytes | Median delta in bytes | Range |
| --- | ---: | ---: | ---: | ---: |
| Standalone WebAssembly | 2,324,889 | 2,338,205 | +13,316 | 13,316 to 13,316 |
| Interactive Server | 47,577 | 47,577 | 0 | 0 to 0 |

The WebAssembly library itself transferred 14,076 compressed bytes. Changes to the linked app and framework assets reduced the net increase by 760 bytes. The Server assembly stays on the server. Use these figures to compare future runs.

## Before publication

Build from a clean checkout of [FeralBool/BlazorQuery](https://github.com/FeralBool/BlazorQuery). Check the repository URL and commit in the manifest and the Source Link mapping in the portable symbols. Confirm NuGet ownership before release. The package checks require the FeralBool author and MIT license. Rerun these checks on the final package. Test AOT separately before claiming support.
