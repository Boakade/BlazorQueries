using Microsoft.AspNetCore.Components.Server.Circuits;
using Shared;

namespace Server;

internal sealed class ConnectionLog(Probe probe) : CircuitHandler
{
    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        probe.Log("connection up");
        return Task.CompletedTask;
    }

    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        probe.Log("connection down");
        if (probe.ReleaseOnDisconnect is { } request)
        {
            probe.Finish(request, false);
        }

        return Task.CompletedTask;
    }
}
