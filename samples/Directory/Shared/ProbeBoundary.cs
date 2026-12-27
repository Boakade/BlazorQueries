using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace Shared;

internal sealed class ProbeRenderException(int id) : Exception(FormattableString.Invariant($"Failed after reading {id}"));

public sealed class ProbeBoundary : ErrorBoundary
{
    [Inject] private Probe Log { get; set; } = null!;

    protected override Task OnErrorAsync(Exception exception)
    {
        if (exception is not ProbeRenderException)
        {
            return base.OnErrorAsync(exception);
        }

        Log.Log(exception.Message);
        return Task.CompletedTask;
    }
}
