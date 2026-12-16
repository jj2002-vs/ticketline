namespace Ticketline.Api.Sla;

public enum HolidaySource
{
    /// <summary>From the GOV.UK bank-holidays feed (bundled snapshot or the weekly refresh).</summary>
    GovUk,

    /// <summary>Added by an admin, e.g. a Christmas shutdown.</summary>
    Manual,
}

/// <summary>A day the desk is closed, for one holiday division. Past rows are never deleted.</summary>
public sealed class Holiday
{
    public int Id { get; set; }

    public required string Division { get; set; }

    public DateOnly Date { get; set; }

    public required string Title { get; set; }

    public HolidaySource Source { get; set; } = HolidaySource.GovUk;
}
