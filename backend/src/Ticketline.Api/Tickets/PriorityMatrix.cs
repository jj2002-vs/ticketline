namespace Ticketline.Api.Tickets;

/// <summary>The standard IT service desk priority matrix: impact × urgency gives P1 to P5.</summary>
public static class PriorityMatrix
{
    //                         Urgency:  High               Medium           Low
    private static readonly Priority[,] Matrix =
    {
        /* Impact High   */ { Priority.Critical, Priority.High,   Priority.Medium },
        /* Impact Medium */ { Priority.High,     Priority.Medium, Priority.Low },
        /* Impact Low    */ { Priority.Medium,   Priority.Low,    Priority.Planning },
    };

    public static Priority Calculate(Impact impact, Urgency urgency)
    {
        if (!Enum.IsDefined(impact)) throw new ArgumentOutOfRangeException(nameof(impact));
        if (!Enum.IsDefined(urgency)) throw new ArgumentOutOfRangeException(nameof(urgency));

        return Matrix[(int)Impact.High - (int)impact, (int)Urgency.High - (int)urgency];
    }
}
