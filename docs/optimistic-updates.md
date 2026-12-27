# Why optimistic updates are outside 1.0

In [the favorites example](blazor-examples.md#remove-a-favorite), the row stays visible until the write succeeds and the refreshed list arrives.

An optimistic update would hide the row as soon as the user selects **Remove**. The [mutation options](../src/FeralBool.BlazorQuery/Mutations/MutationOptions.cs) in `0.1.0` support invalidation. The proposed `OptimisticUpdate` method is outside the 1.0 plan.

## What can go wrong during rollback?

Suppose Ada and Grace are both favorites. Each row has its own mutation handle.

1. The user removes Ada. The page hides Ada while the request runs.
2. The user removes Grace. The server accepts that removal.
3. The server rejects Ada's removal.

The page should show Ada alone. Restoring the list saved before the first request would also bring Grace back. A rollback needs to undo only the rejected change.

## Candidate API

The proposal would add a chainable method to `MutationOptions<TInput>`. It would take a typed key and a function of the current value and write input. The function would return a replacement value without mutating the cached object.

Each submission would track its own change. A missing cache entry would stay missing. A successful change would remain visible until the server supplied updated data. Failure or cancellation would remove only that submission's change.

The client would apply pending changes in submission order when the underlying value changes. It would combine overlapping refresh targets and discard pending changes when the session ends. A refresh failure would leave the write outcome intact.

## Open questions

- How can the client tell whether a response already includes a pending change? Applying an increment twice would display the wrong count.
- When `SetData` replaces a value, which pending changes still apply?
- If cancellation occurs after the server accepts a write, when can the client safely remove the local change?

The [1.0 design](v1.0.md#release-scope) leaves these questions open.
