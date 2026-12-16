using Ticketline.Api.Tickets;

namespace Ticketline.Api.Sla.Rules;

/// <summary>
/// The priority bump on an SLA breach. Priority stays derived from the impact × urgency matrix, so the bump
/// raises urgency one step, or impact once urgency is already High. Each step moves exactly one priority level
/// (P3 → P2, say). A P1 ticket (High/High) can't go higher.
/// </summary>
public static class BreachEscalation
{
    /// <summary>The raised impact and urgency, or null when the ticket is already P1.</summary>
    public static (Impact Impact, Urgency Urgency)? RaiseOneLevel(Impact impact, Urgency urgency)
    {
        if (!Enum.IsDefined(impact)) throw new ArgumentOutOfRangeException(nameof(impact));
        if (!Enum.IsDefined(urgency)) throw new ArgumentOutOfRangeException(nameof(urgency));

        if (urgency < Urgency.High)
        {
            return (impact, urgency + 1);
        }

        if (impact < Impact.High)
        {
            return (impact + 1, urgency);
        }

        return null;
    }
}
