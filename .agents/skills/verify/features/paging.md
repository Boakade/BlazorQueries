# Dependent reads and paging

A developer can fetch unrelated panels independently, wait for a team ID and page search results.

## Sub-features

- `overview` binds profile and unread count independently, then selects a team.
- `search` applies a term and keys the results component.
- `paging` binds Previous, Next, placeholder status and Retry.

## How to get to it (user POV)

Embed `AccountOverview.razor` with a user ID. Use the [search page](../../../../docs/blazor-examples.md#search-and-paging) at `/users/search`. Enter a term in “Find users”, choose Search, then Next or Previous.

## Driving it with verify.ps1

Preconditions: Run the contract doctor. Library mode also needs a full implementation build.

- **Compile the branches.** Run `pwsh -NoProfile -File $verify`. Find `AccountOverview.razor`, `UserSearch.razor` and `UserResults.razor` together in the transcript. Check the Release build for zero errors.
- **Check library compatibility.** Run `pwsh -NoProfile -File $verify -Assembly $dll`. Require successful compilation of the typed team and page fetchers and the previous-data option.

## Gotchas

Use the [directory sample](../../../../samples/Directory/README.md#try-the-directory) with a user who has a team and a search yielding at least two pages. Require a request log showing the team read follows the profile. Keep the previous rows while the next page loads, discard them on failure and reject any rows from an earlier search term. Record missing seed data as a failure.
