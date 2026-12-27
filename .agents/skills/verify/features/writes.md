# Save, remove and refresh

A developer can submit a rename, remove a favorite with no response body and refresh search results from an independent toolbar.

## Sub-features

- `rename` binds the typed result of a rename and its invalidation targets.
- `remove` binds a no-result write and its pending state.
- `toolbar` invalidates a group from a component with an injected client.

## How to get to it (user POV)

Use [RenameUser](../../../../docs/blazor-examples.md#rename-a-user) from `/users/42`, choose Remove on `/favorites`, or embed `DirectoryToolbar.razor` outside the pages imports and choose “Refresh search results”.

## Driving it with verify.ps1

Preconditions: The doctor must select a .NET 10 SDK with C# 14 support for field-backed properties.

- **Compile both return shapes.** Run `pwsh -NoProfile -File $verify`. Confirm `RenameUser.razor`, `Favorites.razor` and `DirectoryToolbar.razor` in the transcript. Require a clean compile.
- **Check the public overloads.** Run `pwsh -NoProfile -File $verify -Assembly $dll` with a full implementation. Require the same files to compile against the real library.

## Gotchas

The cache consumer does not execute these forms. Live proof requires an editable profile, a favorite, a controlled service and a rendered toolbar. Check that double submit sends one write, a rejected rename keeps the draft, and reopening the profile reflects a successful save. Confirm removal by reloading favorites. Check active search refreshes in the request log. Missing data or hosts block those journeys.
