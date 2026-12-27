# Contributing to BlazorQueries

Start with the [quick start](docs/quick-start.md) to try the public API or run the [directory sample](samples/Directory/README.md) to reproduce a rendering issue. The [verification guide](docs/implementation-handoff.md) lists the expected behavior on both hosts.

Reproduce a bug with a failing test before fixing it. For a refactor, test the behavior you need to preserve. Changes to the [public API](docs/public-api.md), including parameter names, need a separate review.

## Where code belongs

| Concern | Where to work | Where to test |
| --- | --- | --- |
| Sharing, retries, invalidation, and retention | [Cache](src/BlazorQueries/Cache) | [Client tests](tests/Client) |
| Rendering, subscriptions, and disposal | [Components](src/BlazorQueries/Components) | [Lifecycle tests](tests/Components) |
| Writes and invalidation on success | [Mutations](src/BlazorQueries/Mutations) | [Mutation tests](tests/Mutations) |
| Contributor checks | [Convention checker](tests/VerifyConventions.ps1) | [Checker tests](tests/VerifyConventions.Tests.ps1) |

`QueryClient` owns one cache per scope. Each `QueryEntry<T>` holds the state for one key. When callers share an `InFlightFetch<T>`, canceling one wait must leave the request running for the others. Run callbacks outside the cache lock.

A `QuerySelection<T>` records what a component read during a render. A `QuerySnapshot<T>` describes the data at that point. A `QueryObserver<T>` subscribes to later changes.

For a sample query, define the key in [DirectoryQueries.cs](samples/Directory/Shared/DirectoryPages/DirectoryQueries.cs). Add the HTTP call in [UserApi.cs](samples/Directory/Shared/DirectoryPages/UserApi.cs) and call `UseQuery` during rendering. For a write, follow [RenameUser.razor](samples/Directory/Shared/DirectoryPages/RenameUser.razor). Keep one `UseMutation` handle per action and specify which keys to invalidate on success.

## C# and Razor style

Indent with four spaces. Put imports above the file-scoped namespace, with `System` first. Put braces on separate lines for all control flow, even for a single statement. Keep short expressions, simple lambdas, and auto-properties compact.

For a multiline lambda, match the indentation of both braces to the line containing `=>`. Indent the body one level further.

```csharp
public static bool CanRetry(int attempts) => attempts < 3;

public void RecordAttempt()
{
    if (_attempts >= 3)
    {
        return;
    }

    _attempts++;
}
```

| Identifier | Style |
| --- | --- |
| Types, methods, properties, constants, and shared static readonly test fixtures | `PascalCase` |
| Interfaces | `IPascalCase` |
| Parameters and locals | `camelCase` |
| Private instance fields | `_camelCase` |
| Private static fields | `s_camelCase` |

Use verbs for actions and `Is`, `Has`, or `Can` for state. Use `var` when the type is clear. Put cancellation tokens last and forward them to the operation they control. Document observable behavior on public and protected members.

Add `Async` to methods and local functions that return `Task` or `ValueTask`, including generic forms. For example, `Task<int[]> LoadRowsAsync()` returns a task, while `Task<int>[] Collect()` returns an array. Keep framework and xUnit test names intact. Test helpers follow the usual rule.

Format identifiers in probe traces and test data with the invariant culture. Compare event prefixes with `StringComparison.Ordinal`. Keep user-facing text in the user's culture.

Review Razor markup, inline C#, and Markdown examples by hand. Move longer component logic into `.razor.cs`. The package tests use example headings and code fences to find the snippets they compile.

## Check your changes

Run these commands from the repository root with Git, the .NET 10 SDK, and PowerShell 7.4 or later.

```powershell
dotnet restore BlazorQueries.slnx
dotnet format whitespace BlazorQueries.slnx --no-restore --verify-no-changes
dotnet format whitespace tests/PackageConsumers --folder --exclude tests/PackageConsumers/node_modules --verify-no-changes
pwsh -NoProfile -File tests/VerifyConventions.Tests.ps1
pwsh -NoProfile -File tests/VerifyConventions.ps1
dotnet build BlazorQueries.slnx -c Release --no-restore -warnaserror -m:1
dotnet test BlazorQueries.slnx -c Release --no-build -m:1
dotnet run --project samples/ClientProbe -c Release --no-build
```

Run `VerifyConventions.ps1` even before you stage changes. It checks tracked and untracked C# files under `src`, `samples`, and `tests`. After a rename, it checks the new path and skips the missing one. It also builds an invalid helper to verify the [naming and culture rules](.editorconfig).

If a whitespace check fails, rerun that command without `--verify-no-changes`. Fix lambda indentation and helper names by hand. If you change the checker, run `VerifyConventions.Tests.ps1` to test it in an isolated Git repository.

## Test both Blazor hosts

Install Node.js 24 and Chrome. The compatibility check uses the local `v0.1.0` tag. The [directory sample](samples/Directory/README.md) exercises both hosts. The [package checks](tests/PackageConsumers/README.md) install the local package in fresh apps, compile the examples, and test trimmed WebAssembly and Interactive Server.

```powershell
npm ci --prefix samples/Directory --ignore-scripts
npm test --prefix samples/Directory
Push-Location samples/Directory
dotnet publish Wasm -c Release -p:PublishTrimmed=true -warnaserror -m:1 --artifacts-path artifacts/trim -o artifacts/wasm
node browser.mjs --trimmed
Pop-Location
npm ci --prefix tests/PackageConsumers --ignore-scripts
pwsh -NoProfile -File tests/PackageConsumers/Verify.ps1 -IncludeBaseline
```
