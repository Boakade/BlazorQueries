# Register and observe profiles

A developer registers query services once and declares live reads in markup or a separate C# partial class.

## Sub-features

- `profile-setup` enables the base in the pages folder.
- `profile-local` uses a fixed list and an ID lambda in markup.
- `profile-property` selects a route ID in code-behind and binds Refresh and Retry.
- `profile-warm` prefetches on pointer entry or keyboard focus.

## How to get to it (user POV)

Copy the [shared application types](../../../../docs/blazor-examples.md#shared-application-types), register services and use the pages imports. Start at `/users` in `DirectoryPage.razor`. Follow `UserLink.razor` or navigate directly to `/users/42`. The detail component spans `UserDetails.razor` and `UserDetails.razor.cs`.

## Driving it with verify.ps1

Preconditions: Contract doctor succeeds. For real library compilation, select the trusted DLL with the driver's assembly instructions.

- **Compile both styles.** Run `pwsh -NoProfile -File $verify`. Require `Register.cs`, `_Imports.razor`, `Fixed.razor`, `DirectoryPage.razor`, both detail files and `UserLink.razor` in the transcript. Require a successful compile with warnings treated as errors.
- **Verify real binding.** Run `pwsh -NoProfile -File $verify -Assembly $dll`. Require the same files and a successful compile without the scaffold.

## Gotchas

Run the [directory sample](../../../../samples/Directory/README.md#run-the-checks) on both interactive hosts. Runtime proof needs delayed profiles 42 and 43, pointer and keyboard prefetch, navigation in both completion orders, retained data on two failed refreshes, and zero observers owned by a departed page. A successful build alone cannot establish any of these.
