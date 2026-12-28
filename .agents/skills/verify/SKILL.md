---
name: verify
description: Verify the BlazorQueries .NET 10 standalone examples, public query API, and typed cache reads. Check the documented contract or run a consumer against a local assembly.
---

# Verify BlazorQueries

Start with the [feature map](features/README.md). Run from the repository root in PowerShell 7.2+ with Git and the .NET 10 SDK, including the ASP.NET Core targeting pack. Use the [directory sample](../../../samples/Directory/README.md#run-the-checks) for browser coverage on Interactive Server and WebAssembly.

## Launch

Use a fresh PowerShell process per run. Each drive creates a private Razor consumer, pins the installed 10.0 SDK and restores from installed packs with remote package sources cleared. No database, credentials, network service, ports or shared profile are needed. Concurrent runs have independent GUID directories. Keep the inputs unchanged until completion.

```powershell
$verify = '.agents/skills/verify/verify.ps1'
pwsh -NoProfile -File $verify -Doctor
```

Require exit 0 and `READY for contract verification`. The driver builds on each invocation. Once the consumer compiles, it can check the negative cases. In assembly modes it also runs the cache consumer before the negative build. No persistent instance needs to be launched.

## Doctor

Repeat the command with `-Doctor` first whenever anything looks off. It reads the Git revision and local changes, SDK list, cookbook headings, snippet counts, client signature and input hashes. With `-Assembly` it checks the assembly name and records its hash. Compare the mode, inputs and build identity with the intended change. Use the same mode for diagnosis and drive. A ready doctor establishes the inputs only.

## Drive

```powershell
pwsh -NoProfile -File $verify
```

Expect `PASS contract verification` and exit 0. The driver extracts the actual [cookbook](../../../docs/blazor-examples.md) fences and the client, registration, query and mutation signatures from the [API](../../../docs/public-api.md). It uses the [page map](../../../tests/PackageConsumers/ExamplePages.psd1) and standard component imports. The [test models](../../../tests/PackageConsumers/PreviewModels.cs.txt) support the separate cache consumer and negative checks. `surface.cs.txt` supplies declaration-only scaffolding for members documented in prose. Contract mode never executes the resulting assembly. Its framework reference belongs only to the disposable consumer. A pass establishes Razor and C# compatibility with the documented signatures.

For a trusted local implementation build, select the exact DLL. Use client mode to exercise typed cache reads in isolation. Remove `-ClientOnly` to require the complete cookbook against the real assembly. Neither mode uses the declaration scaffold. The following command discovers the single Release output under the library directory and stops if the build is missing or ambiguous.

```powershell
$builds = @(Get-ChildItem src/BlazorQueries/bin/Release/net10.0 -File -Filter BlazorQueries.dll -ErrorAction Stop)
if ($builds.Count -ne 1) { throw 'Expected one local Release library build.' }
$dll = $builds[0].FullName
pwsh -NoProfile -File $verify -Assembly $dll -ClientOnly -Doctor
pwsh -NoProfile -File $verify -Assembly $dll -ClientOnly
pwsh -NoProfile -File $verify -Assembly $dll -Doctor
pwsh -NoProfile -File $verify -Assembly $dll
```

Require `PASS client verification` or `PASS assembly verification` for the corresponding mode. A contract pass cannot replace a failed assembly drive. These commands require a built library. Browser interactions, trimmed WASM, packaging, renderer lifetime and concurrent writes require separate evidence. Use the [handoff](../../../docs/implementation-handoff.md) for the exact renderer scenarios.

## Evidence

Open the exact `Evidence` path printed by that run under `.audit/verify/`. Keep `transcript.txt` with revision, input hashes, mapped filenames, commands, exit codes, output digest and final result. Inspect `restore.log`, `compile.log`, `Invalid.cs` and `reject.log`. Expect a clean Release build followed by a deliberately failed build at the three mapped lines. Require `cache.log` from an assembly run for cache claims. Record the mode with every result. Never publish generated binaries or logs containing local paths as package contents.

For runtime proof, drive the public consumer calls, verify both returned values and side effects, and retain the action plus resulting state. The controlled fetch delegate represents the application's external service. Never prefill internal state to demonstrate a successful fetch. For future UI runs capture the action, rendered result, request log and observer counts on both hosts. Missing seeds, failed startup and unimplemented entry points stay explicit failures or blockers.

## Cleanup

The helper disables persistent build servers and removes only its own `work` directory in `finally` on success or failure. Require `cleanup=ok` in the transcript and confirm the logs still exist. Inspect the exact failed run if interrupted. Never remove another run's folder or kill processes by name.

## Helpers

`verify.ps1` is the sole entry point. `surface.cs.txt` and `consumer.cs.txt` are inputs to the scratch build. The consumer is compiled in all modes and executed only with `-Assembly`. Keep the declaration file aligned with the documented keys, result types, and options. The [package checks](../../../tests/PackageConsumers/README.md) compile the README and the favorites quick start separately.
