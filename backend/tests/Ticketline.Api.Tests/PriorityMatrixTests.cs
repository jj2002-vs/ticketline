using Ticketline.Api.Tickets;

namespace Ticketline.Api.Tests;

public sealed class PriorityMatrixTests
{
    [Theory]
    [InlineData(Impact.High, Urgency.High, Priority.Critical)]
    [InlineData(Impact.High, Urgency.Medium, Priority.High)]
    [InlineData(Impact.Medium, Urgency.High, Priority.High)]
    [InlineData(Impact.High, Urgency.Low, Priority.Medium)]
    [InlineData(Impact.Medium, Urgency.Medium, Priority.Medium)]
    [InlineData(Impact.Low, Urgency.High, Priority.Medium)]
    [InlineData(Impact.Medium, Urgency.Low, Priority.Low)]
    [InlineData(Impact.Low, Urgency.Medium, Priority.Low)]
    [InlineData(Impact.Low, Urgency.Low, Priority.Planning)]
    public void Impact_and_urgency_give_the_expected_priority(Impact impact, Urgency urgency, Priority expected)
    {
        Assert.Equal(expected, PriorityMatrix.Calculate(impact, urgency));
    }

    [Fact]
    public void Values_outside_the_matrix_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PriorityMatrix.Calculate((Impact)0, Urgency.High));
        Assert.Throws<ArgumentOutOfRangeException>(() => PriorityMatrix.Calculate(Impact.High, (Urgency)4));
    }
}
