using Ticketline.Api.Sla.Rules;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Tests.Sla.Rules;

public sealed class BreachEscalationTests
{
    public static TheoryData<Impact, Urgency, Impact, Urgency> Raises => new()
    {
        // Urgency goes up first...
        { Impact.Low, Urgency.Low, Impact.Low, Urgency.Medium },
        { Impact.Low, Urgency.Medium, Impact.Low, Urgency.High },
        { Impact.Medium, Urgency.Low, Impact.Medium, Urgency.Medium },
        { Impact.Medium, Urgency.Medium, Impact.Medium, Urgency.High },
        { Impact.High, Urgency.Low, Impact.High, Urgency.Medium },
        { Impact.High, Urgency.Medium, Impact.High, Urgency.High },
        // ...then impact once urgency is High.
        { Impact.Low, Urgency.High, Impact.Medium, Urgency.High },
        { Impact.Medium, Urgency.High, Impact.High, Urgency.High },
    };

    [Theory]
    [MemberData(nameof(Raises))]
    public void Raises_urgency_first_then_impact(Impact impact, Urgency urgency, Impact expectedImpact, Urgency expectedUrgency)
    {
        var raised = BreachEscalation.RaiseOneLevel(impact, urgency);

        Assert.Equal((expectedImpact, expectedUrgency), raised);
    }

    public static TheoryData<Impact, Urgency> BelowP1 => new()
    {
        { Impact.Low, Urgency.Low },
        { Impact.Low, Urgency.Medium },
        { Impact.Low, Urgency.High },
        { Impact.Medium, Urgency.Low },
        { Impact.Medium, Urgency.Medium },
        { Impact.Medium, Urgency.High },
        { Impact.High, Urgency.Low },
        { Impact.High, Urgency.Medium },
    };

    [Theory]
    [MemberData(nameof(BelowP1))]
    public void Each_raise_moves_priority_up_exactly_one_level(Impact impact, Urgency urgency)
    {
        var raised = BreachEscalation.RaiseOneLevel(impact, urgency)!.Value;

        var before = PriorityMatrix.Calculate(impact, urgency);
        var after = PriorityMatrix.Calculate(raised.Impact, raised.Urgency);
        Assert.Equal((int)before - 1, (int)after);
    }

    [Fact]
    public void Never_goes_above_P1()
    {
        Assert.Null(BreachEscalation.RaiseOneLevel(Impact.High, Urgency.High));
        Assert.Equal(Priority.Critical, PriorityMatrix.Calculate(Impact.High, Urgency.High));
    }

    [Fact]
    public void Rejects_values_outside_the_matrix()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BreachEscalation.RaiseOneLevel((Impact)0, Urgency.Low));
        Assert.Throws<ArgumentOutOfRangeException>(() => BreachEscalation.RaiseOneLevel(Impact.Low, (Urgency)4));
    }
}
