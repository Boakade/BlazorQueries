# Directory sample and lifecycle tests

Interactive Server and standalone WebAssembly share the same [Razor pages](Shared/DirectoryPages) and use the [library](../../src/FeralBool.BlazorQuery) through a project reference. The sample registers a one-minute freshness window so it can reuse the completed prefetch when the profile opens. The library defaults to zero so a later prefetch or a new profile observer checks for current data. The link and the profile share a [typed definition](Shared/DirectoryPages/DirectoryQueries.cs) that binds the ID to the scoped service. The profile uses a [code-behind property](Shared/DirectoryPages/UserDetails.razor.cs), and its directory and pager use Razor locals. [Folder imports](Shared/DirectoryPages/_Imports.razor) set the component base once.

## Try the directory

Run these commands in separate terminals from the repository root. Server provides the HTTP API for both apps. Use the loopback addresses shown here so the standalone app can reach it.

```powershell
dotnet run --project samples/Directory/Server -c Release --urls http://127.0.0.1:5218
dotnet run --project samples/Directory/Wasm -c Release --urls http://127.0.0.1:5219
```

Open [Interactive Server](http://127.0.0.1:5218/) or [WebAssembly](http://127.0.0.1:5219/).

1. Focus **Ada Lovelace**. Wait for **Cached** and follow the link. The request counter stays at one. The active queries change from the directory to the profile and its dependent team.
2. Select **Simulate profile failures**. Click **Refresh**, then **Retry**. Both requests return HTTP 503. Ada and her team stay visible. Clear the checkbox and retry to recover.
3. Open **Search directory**, pause searches, then select **Next**. Page 1 stays visible while page 2 loads. Resume to display the next rows.
4. Pause again. Search for **Turing**. The keyed pager starts at page 1 with no rows from the previous search. Resume, then search for **Nobody** to check the empty state.

## Try writes and invalidation

Each browser app or server circuit gets its own demo data. A full reload starts a new demo with the original names and favorites. The local API keeps up to 256 demo records with a one-hour sliding expiration.

1. Open **Ada Lovelace**. Choose **Pause writes**, enter **Ada Byron** and select **Save**. The input and save button stay disabled. Go to **Search directory** and resume writes. The first page shows Ada Byron. The [rename form](Shared/DirectoryPages/RenameUser.razor) invalidates both this page and its group. The active page refreshes once.
2. Select **Refresh search results**. The [toolbar](Shared/DirectoryToolbar.razor) uses the scoped client directly. Open **Ada Byron** and submit **A**. The API rejects the one-letter name. The form keeps the draft.
3. Check **Simulate profile failures**, enter **Ada King** and save again. The heading and input show **Ada King** without another profile request. Select **Refresh** to trigger a read failure. The saved name stays visible. Start another draft, clear the checkbox and select **Retry**. The profile reloads and your draft remains in the input.
4. Open **Favorites**. Pause writes and select **Remove**. Resume writes. The [no-result handle](Shared/DirectoryPages/Favorites.razor) awaits the HTTP 204 response and the favorites refresh. The list becomes empty.

To try cancellation, pause a rename and select **Cancel wait**. The sample pauses inside the service before sending the HTTP request. The form keeps its draft. The library invalidates the profile because the service was invoked. In a real application the server may already have committed a canceled write.

Stop both hosts before running the automated checks.

## Run the checks

Use the .NET 10 SDK, Node.js 22 or later, and Chrome. Run these commands from the repository root in PowerShell. Ports 5218 and 5219 must be free. For Edge, set `$env:BROWSER_CHANNEL = 'msedge'`.

```powershell
dotnet build FeralBool.BlazorQuery.slnx -c Release
dotnet test FeralBool.BlazorQuery.slnx -c Release --no-build
Set-Location samples/Directory
npm ci --ignore-scripts
npm test
```

The [browser test](browser.mjs) starts and stops both apps. It runs the [directory journey](directory.mjs), the [write scenarios](mutations.mjs), and the renderer regressions. The [prefetch checks](prefetch.mjs) use both the sample setting and the library default. They verify the four sequential request counts in the [preview plan](../../docs/v1.0.0-preview.md#1-check-request-counts-and-lifecycle-behavior) and exercise the same policies with the first request held open until the profile attaches. It writes screenshots, HTTP and service counts, observed keys and event logs under `artifacts/`. The tests check endpoint counts after double submission and overlapping invalidation. They expect HTTP 400 for a rejected rename and HTTP 503 for simulated read failures.

To check trimming, run these commands in the same folder. The driver serves the published files over loopback, starts the API and records `artifacts/Trimmed.json`.

```powershell
dotnet publish Wasm -c Release -p:PublishTrimmed=true -o artifacts/wasm
node browser.mjs --trimmed
```

## Controlled lifecycle checks

These pages use the same library client with zero stale time and a [controlled service](Shared/Probe.cs). The sample uses an internal trace to count attachments and record the callback sequence. Consumer pages need only the public API.

Open [Server](http://127.0.0.1:5218/users/42) or [WebAssembly](http://127.0.0.1:5219/users/42). Start each row with a full reload of `/users/42` unless the row specifies another path. Each service call waits for **Release** or **Reject**, even after cancellation. The number after the name identifies the request. Expand **Event log** to see each component's reads, acknowledgements and subscriptions.

These were the results in Chrome for both hosts and the trimmed client. Request counts include all calls since the reload. Repeated keys in the last column identify separate observers.

| Steps | Visible result | Calls | Observed IDs |
| --- | --- | ---: | --- |
| Open `/control`, release the request and render 100 times. | User 42 #1 | 1 | None |
| Release the profile and render 100 times. | User 42 #1 | 1 | 42 |
| Continue the previous row. Refresh, reject, retry and reject again. | User 42 #1, Request failed, Retry | 3 | 42 |
| Toggle the second profile, then toggle the first mount off. Release #1. | Both share #1. The remaining panel shows User 42 #1. | 1 | 42 twice, then once |
| Follow **User 43** with #1 pending. Release #2. | User 43 #2 | 2 | 43 |
| Continue the previous row. Hide the profile and read it in the handler. | No name | 2 | None |
| Show it again, reject #3, retry, release #4 and finally release #1. | User 43 #4. Only names for 43 appeared after navigation. | 4 | 43 |
| Toggle the mount off during loading. Release #1. | No profile or later render by the disposed component | 1 | None |
| Continue the previous row. Toggle branches, release both and reverse them. | User 44 #3 appears above User 42 #2. | 3 | 42 and 44 |
| Hide 42, hide 44, then retry the hidden result. | First only 44 remains, then neither name appears. | 3 | 44, then none |

Server also passed these checks in `npm test`.

- The initial HTML contained loading text, zero requests and zero observers. Activation started one request. Standalone WebAssembly has no server prerender.
- A second tab in the same browser context loaded 42 independently. Rejecting its first call left the first tab's successful value intact.
- **Select 43 then 44** yields between selections. The test holds outgoing WebSocket traffic after the first incoming update. It checks that 43 and 44 both rendered before either callback ran. With acknowledgements held, 42 still owned the only subscription and request. After release, only 44 remained subscribed. Request #2 returned User 44. No request ran for 43.

## Render suppression, errors and disposal

Open [Server](http://127.0.0.1:5218/lifecycle) or [WebAssembly](http://127.0.0.1:5219/lifecycle). Start each row with a fresh page and request #1 for 42 still pending. The [browser checks](lifecycle.mjs) run these cases on both hosts and the trimmed client.

| Action | Observed behavior |
| --- | --- |
| Toggle rendering off, select 43, release #1, then toggle rendering on. | While `ShouldRender` returned false the parent showed 43 and the panel still showed 42 loading. Only 42 was observed. The next allowed render switched to 43 and started #2. |
| Fail during render, then recover. | The panel threw after reading 43. The error boundary removed it, canceling #1. No request started for 43. Recovery mounted a new panel for 44. |
| Fail on second render, then recover. | The first render queued 43. The second threw after reading 44. Neither read started a request. Only the recovered panel fetched 44. Releasing #1 last left User 44 #2 visible. |
| Render twice. | The same panel rendered 43 and 44 before either callback. The callbacks ran in order. Only 44 attached and fetched. A subsequent change to 45 also worked. |
| Render twice and remove. | The panel disposed before either callback. Its only request was canceled, and zero observers remained. Remounting fetched 45 once. A late reply for 42 had no effect. |

[BatchStep](Shared/BatchStep.razor) invokes the panel or parent synchronously during parameter delivery. The [renderer test](../../tests/Components/LifecycleTests.cs) checks that the same panel appears twice in one display batch. In the browser, expand **Event log** to see both renders queued before the first `ack`. Each `ack` marks entry to the component's after-render hook.

The browser also drives these host-specific checks.

- **Server, delayed acknowledgements.** With browser replies held, **Remove after two updates** disposed the panel while two separate renders were outstanding. Returning the replies left it disposed. Remounting fetched 45 once.
- **Server, retained circuit.** The [circuit handler](Server/ConnectionLog.cs) completed #1 between disconnect and reconnect. Chrome opened a new WebSocket, the original observer displayed User 42 #1 and a later selection fetched 45. A second test discarded the acknowledgements for 43 and 44 before closing the connection. On reconnect the [server replayed the buffered batches](https://github.com/dotnet/aspnetcore/blob/release/10.0/src/Components/Server/src/Circuits/RemoteRenderer.cs#L177-L183). Only 44 fetched. This covers reconnecting to a retained circuit. Expired circuits and server restarts are outside this test.
- **Standalone WebAssembly.** Chrome went offline after startup. Releasing the in-memory request updated the panel locally. After returning online, selecting 45 worked. There is no server circuit here. This check covers local rendering during connectivity changes and makes no HTTP recovery claim.

## Why the boundary matters

The [negative control](../../tests/Components/LifecycleTests.cs) renders 42 and 43 before acknowledging either. With one mutable set, the first callback sees both keys. After it clears the set, the second sees none. An event handler can also call a getter between those callbacks. Parameter changes alone cannot identify a render caused by a local event.

[QueryComponentBase](../../src/FeralBool.BlazorQuery/Components/QueryComponentBase.cs) uses two C# virtual methods. `RenderBoundary` seals the [ComponentBase rendering method](https://github.com/dotnet/aspnetcore/blob/release/10.0/src/Components/Components/src/ComponentBase.cs). `QueryComponentBase` declares a new virtual `BuildRenderTree` that Razor overrides. The sealed method reaches the generated method through a private protected override. This brackets the component's own markup without reflection or changes to the Razor compiler.

- Each successful render queues one map of equal typed keys. Consecutive renders reuse the same observation while a key stays visible. A getter outside the render reads a snapshot. It cannot change the map.
- Each after-render callback consumes one map. It detaches departed observations and skips new ones already superseded by a later render. A key that disappears and returns gets a new observation. Old retry delegates cannot reactivate it.
- An attachment checks whether a response settled since the first read. A new success or failure triggers a render. Otherwise the observation starts or joins a request. Counting cancellation as a settled response left a rapidly restored branch idle in the regression test.
- The [scoped client](../../src/FeralBool.BlazorQuery/Cache/QueryClient.Fetch.cs) owns pending operations. It checks operation identity before applying a reply and cancels when the last observer and imperative waiter leave. A retry can use a surviving observer's delegate.
- The [code-behind property](Shared/Pages/ProfilePanel.razor.cs) binds the argument to the key. The [inline lambda](Shared/Pages/Branches.razor) captures the loop's immutable ID. Capturing a mutable route parameter could fetch a different user on retry.

## Compatibility

The intermediate base must be public because `QueryComponentBase` is public. Its constructor is restricted to the library and it is hidden from IntelliSense.

The queue relies on one after-render notification per successful interactive render of a surviving component. The [.NET 10 renderer](https://github.com/dotnet/aspnetcore/blob/release/10.0/src/Components/Components/src/RenderTree/Renderer.cs#L797-L885) currently iterates updated components for this callback. Blazor supplies no render ID to it. Keep the overlapping-render tests when changing framework versions. Only the test display subclasses the framework's version-sensitive `Renderer` to hold updates. Neither host nor the adapter uses render-tree internals.

Follow the [component lifecycle contract](../../docs/public-api.md#component-lifecycle). Overrides of `OnAfterRender` and `Dispose(bool)` must call the base implementation. Components with async disposal must also call `Dispose()`. Deferred child content rendered by another component remains outside the contract.

These checks cover project references and browser execution. Packed NuGet consumers and AOT require separate checks.
