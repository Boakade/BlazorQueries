# Validate the local NuGet package

Run these commands from the repository root with the .NET 10 SDK, PowerShell 7.4+, Node.js 24 and Chrome installed. Set `BROWSER_CHANNEL=msedge` to use Edge. Restore needs access to NuGet.org and npm.

```powershell
dotnet build BlazorQueries.slnx -c Release -warnaserror -m:1
dotnet test BlazorQueries.slnx -c Release --no-build -m:1
npm ci --prefix tests/PackageConsumers --ignore-scripts
pwsh -NoProfile -File tests/PackageConsumers/Verify.ps1 -IncludeBaseline
```

[CI](../../.github/workflows/verify.yml) also runs the [Directory sample](../../samples/Directory/README.md) on both hosts and after trimming. All artifacts stay local.

`-IncludeBaseline` requires the local `v0.1.0` tag. It extracts the original README and guides and updates only the namespace imports and registration method in their examples. It compiles those examples against the candidate in a separate package cache and checks the restored hash. Omit the switch for a current-only run in a shallow checkout. CI runs both sets.

## What a pass means

[Verify.ps1](Verify.ps1) prints a fresh directory under `.audit/package/`. Find the NuGet package, symbols, manifest, and SHA-256 in `feed/`. [Inspect.ps1](Inspect.ps1) checks dependencies, XML documentation, Source Link, embedded sources, and matching symbols.

Run the script from the repository root. Each app gets its own package cache. The script rejects project references and verifies the restored package hash.

| Build | Browser check |
| --- | --- |
| Plain | One HTTP profile read after interactivity using a standard component |
| Query | Same HTTP service and rendering result using the package. Check prerendering, request count and browser assets |
| Scenarios | Two simultaneous consumers, late navigation results, retries, repeated failures, cache defaults and expiry, conditional reads, paging, writes, invalidation and account changes |

The browser checks that two Server circuits can cache different values for the same key. On both hosts, it tests a rename for user 42 that finishes after navigation to 43. Reopening 42 shows the saved name without another request, even after a list refresh fails.

The WebAssembly apps use [partial trimming](https://learn.microsoft.com/en-us/aspnet/core/blazor/host-and-deploy/configure-trimmer?view=aspnetcore-10.0). The library opts in with `IsTrimmable`. Verification fails if the linker copies the library unchanged.

## Examples and compatibility

[Examples.ps1](Examples.ps1) compiles the packaged README and the [favorites quick start](../../docs/quick-start.md) as separate apps with the same in-memory service. It also compiles the [standalone pages](../../docs/blazor-examples.md), design examples, API examples, and [preview calls](Preview.razor). It skips declaration-only signatures.

Map each standalone example heading to one Razor file in [ExamplePages.psd1](ExamplePages.psd1). The [test models](PreviewModels.cs.txt) support the preview and cache checks. The pages need only BlazorQueries and standard Blazor imports.

The compiler must reject all six invalid calls at the expected lines. See `examples/reject.log`. Review [new signatures](../../src/BlazorQueries/PublicAPI.Unshipped.txt) against the [1.0.0 baseline](../../src/BlazorQueries/PublicAPI.Shipped.txt). The adapted examples check source migration. Existing binaries still reference the old assembly and need a rebuild.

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

Build from a clean checkout of [Boakade/BlazorQueries](https://github.com/Boakade/BlazorQueries). Check the repository URL and commit in the manifest and the Source Link mapping in the portable symbols. Confirm NuGet ownership before release. The package checks require the Boakade author and MIT license. Rerun these checks on the final package. Test AOT separately before claiming support.
