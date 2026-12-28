# Save, remove and refresh

## How to get to it

Use the [standalone mutation examples](../../../../docs/blazor-examples.md#rename-a-user).

- Select **Rename** at `/examples/rename` and check the saved name.
- Select **Remove Ada** twice at `/examples/remove`. Only the first attempt fails.
- Select **Refresh both** at `/examples/group` and check both scores.

## Driving it with verify.ps1

Run the doctor for each mode. Run `pwsh -NoProfile -File $verify`, then repeat with `-Assembly $dll`. Require a clean build with `RenameUser.razor`, `RemoveFavorite.razor`, and `Scores.razor` in the transcript.

## Gotchas

The cache consumer does not execute the buttons. For overlapping saves, rejected writes, and active search refreshes, run the [directory sample](../../../../samples/Directory/README.md#try-writes-and-invalidation) on both hosts.
