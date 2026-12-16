using Ticketline.Api.Sla;
using Ticketline.Api.Users;

namespace Ticketline.Api.Teams;

/// <summary>A group of agents who work a queue, e.g. Service Desk or Infrastructure.</summary>
public sealed class Team
{
    public int Id { get; set; }

    public required string Name { get; set; }

    /// <summary>Working hours and holidays this team's SLA clocks count against.</summary>
    public int CalendarId { get; set; }
    public BusinessCalendar Calendar { get; private set; } = null!;

    /// <summary>Who hears about breaches and at-risk tickets. Optional.</summary>
    public Guid? LeadId { get; set; }
    public AppUser? Lead { get; private set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>An agent's membership of a team. Only agents and admins should be members.</summary>
public sealed class TeamMember
{
    public int TeamId { get; set; }
    public Team Team { get; private set; } = null!;

    public Guid UserId { get; set; }
    public AppUser User { get; private set; } = null!;

    /// <summary>Inactive members (on leave, moved on) keep their history but get no new tickets.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>When this member was last given a ticket automatically; round-robin picks the oldest.</summary>
    public DateTimeOffset? LastAssignedAt { get; set; }
}

/// <summary>The teams every environment starts with (seeded by migration, so their IDs are fixed).</summary>
public static class TeamIds
{
    public const int ServiceDesk = 1;
    public const int DesktopSupport = 2;
    public const int Infrastructure = 3;
}
