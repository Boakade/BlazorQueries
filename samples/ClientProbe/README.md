# Run the scoped client probe

Run this command from the repository root with the .NET 10 SDK.

```sh
dotnet run --project samples/ClientProbe -c Release
```

The probe starts Kestrel on a free loopback port. Expect one HTTP request for
100 cold reads in Alice's scope. Bob uses the same key in a second scope.
The probe clears Bob's cache during a refresh, delivers the late reply, and
checks both caches. The probe installs a synchronization context for that
refresh so it can run the client's response callback before checking the
caches. A failed check or timeout exits with a nonzero status.
