# Register and observe queries

## How to get to it

Register BlazorQueries once. Copy a [standalone page](../../../../docs/blazor-examples.md) into the app.

- Open `/examples/list` to see the names.
- Select **Refresh** at `/examples/refresh` or **Retry** at `/examples/retry`.
- Open `/examples/users/1` and `/examples/users/2` to change the key.
- Hover or focus **Show profile** at `/examples/prefetch` before selecting it.

## Driving it with verify.ps1

Run the doctor for each mode. Run `pwsh -NoProfile -File $verify`, then repeat with `-Assembly $dll`. Require a clean build with `NameList.razor`, `RefreshNumber.razor`, `RetryRead.razor`, `UserDetails.razor`, and `ProfilePreview.razor` in the transcript. The [package checks](../../../../tests/PackageConsumers/README.md) compile the separate code-behind example.

## Gotchas

Run the [directory sample](../../../../samples/Directory/README.md#run-the-checks) on both interactive hosts. Runtime proof needs delayed profiles 42 and 43, pointer and keyboard prefetch, navigation in both completion orders, retained data on two failed refreshes, and zero observers owned by a departed page. A successful build alone cannot establish any of these.
