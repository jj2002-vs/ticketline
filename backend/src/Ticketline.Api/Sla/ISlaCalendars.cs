namespace Ticketline.Api.Sla;

/// <summary>Finds the working calendar a ticket's SLA clocks count against.</summary>
public interface ISlaCalendars
{
    /// <summary>
    /// The calendar of <paramref name="teamId"/>'s team, or the default UK calendar when the ticket has no team
    /// (or the team no longer exists).
    /// </summary>
    Task<WorkingCalendar> ForTeamAsync(int? teamId, CancellationToken ct);
}
