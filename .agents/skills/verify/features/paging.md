# Dependent reads and paging

## How to get to it

Use the [standalone pages](../../../../docs/blazor-examples.md#parallel-queries).

- Open `/examples/parallel` and check that the name appears before the unread count.
- Open `/examples/team` and check for **Team 7**.
- Search for **Ben** at `/examples/search`.
- Select **Next** at `/examples/paging`. Page 1 stays visible until page 2 loads.

## Driving it with verify.ps1

Run the doctor for each mode. Run `pwsh -NoProfile -File $verify`, then repeat with `-Assembly $dll`. Require a clean build with `ParallelReads.razor`, `TeamName.razor`, `NameSearch.razor`, and `PagedResults.razor` in the transcript.

## Gotchas

Use the [directory sample](../../../../samples/Directory/README.md#try-the-directory) with a user who has a team and a search yielding at least two pages. Require a request log showing the team read follows the profile. Keep the previous rows while the next page loads, discard them on failure and reject any rows from an earlier search term. Record missing seed data as a failure.
