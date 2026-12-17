using Ticketline.Api.Teams;
using Ticketline.Api.Users;

namespace Ticketline.Api.Tickets;

public enum TicketStatus { New, Open, Pending, Resolved, Closed }

/// <summary>How many people the issue affects.</summary>
public enum Impact { Low = 1, Medium = 2, High = 3 }

/// <summary>How quickly the person needs it fixed.</summary>
public enum Urgency { Low = 1, Medium = 2, High = 3 }

/// <summary>P1 to P5. Stored as its number so sorting by priority is a plain numeric sort.</summary>
public enum Priority { Critical = 1, High = 2, Medium = 3, Low = 4, Planning = 5 }

public static class PriorityExtensions
{
    /// <summary>"P2 High", the way agents talk about priorities.</summary>
    public static string Label(this Priority priority) => $"P{(int)priority} {priority}";
}

public sealed class Ticket
{
    public int Id { get; private set; }

    public required string Title { get; set; }
    public required string Description { get; set; }

    public TicketStatus Status { get; private set; } = TicketStatus.New;
    public Impact Impact { get; private set; } = Impact.Low;
    public Urgency Urgency { get; private set; } = Urgency.Low;
    public Priority Priority { get; private set; } = Priority.Planning;

    public int CategoryId { get; set; }
    public Category Category { get; private set; } = null!;

    public string? AffectedDevice { get; set; }

    /// <summary>Copied from the requester's profile when the ticket is raised, so reports stay accurate if they move.</summary>
    public string? Department { get; set; }
    public string? Location { get; set; }

    public Guid RequesterId { get; set; }
    public AppUser Requester { get; private set; } = null!;

    public Guid? AssigneeId { get; private set; }
    public AppUser? Assignee { get; private set; }

    /// <summary>The team whose queue the ticket sits in (from its category, unless moved).</summary>
    public int? TeamId { get; private set; }
    public Team? Team { get; private set; }

    /// <summary>When an agent first replied publicly. Set once; internal notes don't count.</summary>
    public DateTimeOffset? FirstRespondedAt { get; private set; }

    public string? Resolution { get; private set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>PostgreSQL's xmin row version, used to catch two people editing the same ticket at once.</summary>
    public uint Version { get; private set; }

    /// <summary>Puts the ticket in a team's queue (or none, with null).</summary>
    public void SetTeam(int? teamId) => TeamId = teamId;

    /// <summary>Records the first public agent reply. Later replies don't move it.</summary>
    public void MarkFirstResponse(DateTimeOffset at) => FirstRespondedAt ??= at;

    public void SetPriorityInputs(Impact impact, Urgency urgency)
    {
        Impact = impact;
        Urgency = urgency;
        Priority = PriorityMatrix.Calculate(impact, urgency);
    }

    /// <summary>
    /// Assigns the ticket (or unassigns it, with null). A person picking up a New ticket opens it; automatic
    /// routing passes <paramref name="openIfNew"/> false so the ticket stays New until someone actually looks at it.
    /// </summary>
    public void AssignTo(Guid? assigneeId, DateTimeOffset now, bool openIfNew = true)
    {
        AssigneeId = assigneeId;
        if (openIfNew && assigneeId is not null && Status == TicketStatus.New)
        {
            Status = TicketStatus.Open;
        }
        UpdatedAt = now;
    }

    /// <summary>Moves to a new status. Check the move with <see cref="TicketWorkflow.Check"/> first.</summary>
    public void MoveTo(TicketStatus status, string? resolution, DateTimeOffset now)
    {
        var previous = Status;
        Status = status;
        UpdatedAt = now;

        switch (status)
        {
            case TicketStatus.Resolved:
                Resolution = resolution;
                ResolvedAt = now;
                break;
            case TicketStatus.Closed:
                Resolution = resolution ?? Resolution;
                ClosedAt = now;
                break;
            default:
                if (previous == TicketStatus.Resolved)
                {
                    // Reopened: the earlier fix didn't work.
                    Resolution = null;
                    ResolvedAt = null;
                }
                break;
        }
    }
}

public sealed class Category
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>The team new tickets in this category go to.</summary>
    public int? DefaultTeamId { get; set; }
}
