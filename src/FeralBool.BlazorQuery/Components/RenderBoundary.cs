using System.ComponentModel;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace FeralBool.BlazorQuery;

/// <summary>Brackets Razor rendering for <see cref="QueryComponentBase"/>. Derive from that class.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class RenderBoundary : ComponentBase
{
    private protected RenderBoundary()
    {
    }

    /// <inheritdoc />
    protected sealed override void BuildRenderTree(RenderTreeBuilder builder) => RenderPage(builder);

    private protected abstract void RenderPage(RenderTreeBuilder builder);
}
