using System.Globalization;
using Shared;
using Xunit;

namespace FeralBool.BlazorQuery.Components.Tests;

public sealed class ProbeTests
{
    [Fact]
    public void Trace_identifiers_are_independent_of_the_current_culture()
    {
        var original = CultureInfo.CurrentCulture;
        var culture = (CultureInfo)original.Clone();
        culture.NumberFormat.NegativeSign = "minus";
        try
        {
            CultureInfo.CurrentCulture = culture;
            var probe = new Probe();
            var key = UserQueries.ById(-42);

            probe.Rendered(-1, [key], 1);
            probe.Acknowledged(-1, [key]);

            Assert.Equal(["render -1 [-42] pending 1", "ack -1 [-42]"], probe.Events);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
