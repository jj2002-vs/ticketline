using Ticketline.Api.Sla;

namespace Ticketline.Api.Tickets;

public sealed record CreateTicketRequest(
    string Title,
    string Description,
    int CategoryId,
    Urgency Urgency,
    string? AffectedDevice = null,
    string? Location = null,
    Impact? Impact = null,
    Guid? RequesterId = null);

/// <summary>
/// Agent edits. Fields left out (null) stay as they are; an empty string clears an optional field.
/// Moving to another team keeps the assignee only if they're an active member of that team.
/// </summary>
public sealed record UpdateTicketRequest(
    uint Version,
    string? Title = null,
    string? Description = null,
    int? CategoryId = null,
    Impact? Impact = null,
    Urgency? Urgency = null,
    string? AffectedDevice = null,
    string? Location = null,
    int? TeamId = null);

public sealed record AssignTicketRequest(uint Version, Guid? AssigneeId);

public sealed record ChangeStatusRequest(uint Version, TicketStatus Status, string? Resolution = null);

public sealed record PersonRef(Guid Id, string DisplayName);

public sealed record CategoryResponse(int Id, string Name);

/// <summary>The team whose queue a ticket sits in.</summary>
public sealed record TeamRef(int Id, string Name);

public sealed record TicketSummary(
    int Id,
    string Title,
    TicketStatus Status,
    Priority Priority,
    string Category,
    TeamRef? Team,
    PersonRef Requester,
    PersonRef? Assignee,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    // The later of the last change to the ticket and its newest comment the viewer can see.
    DateTimeOffset LastActivityAt)
{
    public string Reference => TicketReference.For(Id);

    /// <summary>The SLA clocks: both for agents; for staff only the resolution clock, without internal detail.</summary>
    public TicketSla Sla { get; init; } = TicketSla.None;
}

public sealed record TicketDetail(
    int Id,
    string Title,
    string Description,
    TicketStatus Status,
    Impact Impact,
    Urgency Urgency,
    Priority Priority,
    CategoryResponse Category,
    TeamRef? Team,
    string? AffectedDevice,
    string? Department,
    string? Location,
    PersonRef Requester,
    PersonRef? Assignee,
    string? Resolution,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ResolvedAt,
    DateTimeOffset? ClosedAt,
    uint Version)
{
    public string Reference => TicketReference.For(Id);

    /// <summary>The SLA clocks: both for agents; for staff only the resolution clock, without internal detail.</summary>
    public TicketSla Sla { get; init; } = TicketSla.None;
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public static class TicketReference
{
    public const string Prefix = "TL-";

    public static string For(int id) => $"{Prefix}{id}";
}
