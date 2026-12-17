using Ticketline.Api.Sla;

namespace Ticketline.Api.Tests.Sla;

public sealed class SlaPolicyTests
{
    [Fact]
    public void Each_kind_of_clock_reads_its_own_target()
    {
        var policy = new SlaPolicy { FirstResponseMinutes = 60, ResolutionMinutes = 480 };

        Assert.Equal(60, policy.TargetFor(ClockKind.FirstResponse));
        Assert.Equal(480, policy.TargetFor(ClockKind.Resolution));
    }
}
