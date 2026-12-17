using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketline.Api.Auth;
using Ticketline.Api.Data;
using Ticketline.Api.Sla.Holidays;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Sla;

/// <summary>The SLA targets for one priority, in minutes (business minutes unless the policy runs 24/7).</summary>
public sealed record SlaPolicyResponse(
    Priority Priority,
    string PriorityLabel,
    int FirstResponseMinutes,
    int ResolutionMinutes,
    bool UsesBusinessHours,
    int AtRiskPercent);

/// <summary>Every field is required, so a missing one can't quietly switch a policy to 24/7 or zero.</summary>
public sealed record UpdateSlaPolicyRequest(
    int? FirstResponseMinutes,
    int? ResolutionMinutes,
    bool? UsesBusinessHours,
    int? AtRiskPercent);

/// <summary>Working hours that SLA clocks count against. Times are local to <see cref="TimeZoneId"/>, as "HH:mm".</summary>
public sealed record CalendarResponse(
    int Id,
    string Name,
    string TimeZoneId,
    string HolidayDivision,
    WorkWeek WorkDays,
    string OpensAt,
    string ClosesAt,
    // How many teams (active or not) count their tickets against this calendar.
    int TeamCount);

/// <summary>
/// Name, time zone and bank-holiday division are required. Work days default to Monday–Friday and the hours to
/// 09:00–17:00. Work days are WorkWeek names, comma separated for a mix: "Weekdays", "Weekdays, Saturday".
/// </summary>
public sealed record CreateCalendarRequest(
    string? Name,
    string? TimeZoneId,
    string? HolidayDivision,
    string? WorkDays = null,
    string? OpensAt = null,
    string? ClosesAt = null);

/// <summary>Fields left out (null) stay as they are.</summary>
public sealed record UpdateCalendarRequest(
    string? Name = null,
    string? TimeZoneId = null,
    string? HolidayDivision = null,
    string? WorkDays = null,
    string? OpensAt = null,
    string? ClosesAt = null);

public sealed record HolidayResponse(DateOnly Date, string Title, HolidaySource Source);

/// <summary>
/// Admin settings for SLA targets (one policy per priority) and working calendars. Agents can read them; only
/// admins change them. Saves are last-write-wins: these are rare edits by a handful of admins, so they carry no
/// version check.
/// </summary>
public static class SlaSettingsEndpoints
{
    public const int MinTargetMinutes = 5;

    /// <summary>90 days of minutes: generous for P5, and small enough that due-time maths stays sane.</summary>
    public const int MaxTargetMinutes = 129_600;

    public const int MinAtRiskPercent = 50;
    public const int MaxAtRiskPercent = 95;
    public const int CalendarNameMax = 80;
    public const int TimeZoneIdMax = 64;

    /// <summary>The longest holiday range one request can ask for.</summary>
    public const int HolidayRangeMaxYears = 3;

    /// <summary>The latest start a holiday range can have, so the longest range from it still ends on a real date.</summary>
    private static readonly DateOnly LatestHolidayStart = DateOnly.MaxValue.AddYears(-HolidayRangeMaxYears);

    private const string UniqueViolation = "23505";
    private static readonly string[] TimeFormats = ["HH:mm", "HH:mm:ss"];
    private const WorkWeek EveryDay = WorkWeek.Weekdays | WorkWeek.Saturday | WorkWeek.Sunday;

    public static void MapSlaSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        var policies = app.MapGroup("/api/sla/policies").WithTags("SLA settings");
        policies.MapGet("", ListPoliciesAsync).RequireAuthorization(Policies.AgentOrAdmin);
        policies.MapPut("/{priority}", UpdatePolicyAsync).RequireAuthorization(Policies.Admin);

        var calendars = app.MapGroup("/api/calendars").WithTags("SLA settings");
        calendars.MapGet("", ListCalendarsAsync).RequireAuthorization(Policies.AgentOrAdmin);
        calendars.MapPost("", CreateCalendarAsync).RequireAuthorization(Policies.Admin);
        calendars.MapPatch("/{id:int}", UpdateCalendarAsync).RequireAuthorization(Policies.Admin);
        calendars.MapGet("/{id:int}/holidays", ListHolidaysAsync).RequireAuthorization(Policies.AgentOrAdmin);
    }

    public static string PriorityLabel(Priority priority) => $"P{(int)priority} {priority}";

    // ---------- SLA policies ----------

    private static async Task<Ok<List<SlaPolicyResponse>>> ListPoliciesAsync(TicketlineDbContext db)
    {
        var rows = await db.SlaPolicies.AsNoTracking().ToListAsync();
        return TypedResults.Ok(rows.OrderBy(p => (int)p.Priority).Select(ToResponse).ToList());
    }

    /// <summary>
    /// Changes the targets for one priority (<c>Critical</c>, <c>High</c>… or <c>P1</c>–<c>P5</c>). Only clocks
    /// started after the save use the new targets: running clocks keep the target and due time they started with.
    /// </summary>
    private static async Task<Results<Ok<SlaPolicyResponse>, NotFound, ValidationProblem>> UpdatePolicyAsync(
        string priority,
        UpdateSlaPolicyRequest request,
        TicketlineDbContext db,
        CalendarProvider calendars,
        TimeProvider time)
    {
        if (!TryParsePriority(priority, out var parsed))
        {
            return TypedResults.NotFound();
        }

        var policy = await db.SlaPolicies.SingleOrDefaultAsync(p => p.Priority == parsed);
        if (policy is null)
        {
            return TypedResults.NotFound();
        }

        var errors = new Dictionary<string, string[]>();
        var firstResponse = Minutes(request.FirstResponseMinutes, "firstResponseMinutes", errors);
        var resolution = Minutes(request.ResolutionMinutes, "resolutionMinutes", errors);
        if (firstResponse is not null && resolution is not null && firstResponse > resolution)
        {
            errors["firstResponseMinutes"] = ["The first response target can't be longer than the resolution target."];
        }
        if (request.UsesBusinessHours is null)
        {
            errors["usesBusinessHours"] = ["Choose business hours or 24/7."];
        }
        if (request.AtRiskPercent is not { } atRisk)
        {
            errors["atRiskPercent"] = ["This is required."];
        }
        else if (atRisk is < MinAtRiskPercent or > MaxAtRiskPercent)
        {
            errors["atRiskPercent"] = [$"Use a percentage from {MinAtRiskPercent} to {MaxAtRiskPercent}."];
        }
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        // Business-hours targets have to fit every set of working hours a team could count them on. The resolution
        // target is the longer of the two, so checking it covers first response too.
        if (request.UsesBusinessHours == true
            && await ShortestHoursAsync(db, calendars, time.GetUtcNow()) is { } shortest
            && resolution!.Value > shortest.Capacity.TotalMinutes)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["resolutionMinutes"] = [$"The working hours \"{shortest.Name}\" only fit about {Hours(shortest.Capacity.TotalMinutes)} "
                    + "of work into two years, so a ticket counted on them could never reach this target. Use a shorter one, or count it 24/7."],
            });
        }

        policy.FirstResponseMinutes = firstResponse!.Value;
        policy.ResolutionMinutes = resolution!.Value;
        policy.UsesBusinessHours = request.UsesBusinessHours!.Value;
        policy.AtRiskPercent = request.AtRiskPercent!.Value;
        await db.SaveChangesAsync();

        return TypedResults.Ok(ToResponse(policy));
    }

    private static int? Minutes(int? value, string field, Dictionary<string, string[]> errors)
    {
        if (value is not { } minutes)
        {
            errors[field] = ["This is required."];
            return null;
        }
        if (minutes is < MinTargetMinutes or > MaxTargetMinutes)
        {
            errors[field] = [$"Use a target from {MinTargetMinutes} minutes to {MaxTargetMinutes / (24 * 60)} days."];
            return null;
        }
        return minutes;
    }

    /// <summary>The working hours with the least time to offer a clock starting now, or null if there are none.</summary>
    private static async Task<(string Name, TimeSpan Capacity)?> ShortestHoursAsync(
        TicketlineDbContext db, CalendarProvider calendars, DateTimeOffset now)
    {
        (string Name, TimeSpan Capacity)? shortest = null;
        foreach (var row in await db.BusinessCalendars.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, c.Name }).ToListAsync())
        {
            var capacity = BusinessTime.Capacity(await calendars.ForCalendarAsync(row.Id, CancellationToken.None), now);
            if (shortest is null || capacity < shortest.Value.Capacity)
            {
                shortest = (row.Name, capacity);
            }
        }
        return shortest;
    }

    /// <summary>The business-hours policy with the longest target, or null when every priority runs 24/7.</summary>
    private static async Task<SlaPolicy?> LongestBusinessTargetAsync(TicketlineDbContext db) =>
        (await db.SlaPolicies.AsNoTracking().Where(p => p.UsesBusinessHours).ToListAsync())
            .MaxBy(p => Math.Max(p.FirstResponseMinutes, p.ResolutionMinutes));

    private static string Hours(double minutes) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Floor(minutes / 60):N0} hours");

    private static bool TryParsePriority(string value, out Priority priority)
    {
        priority = default;
        if (value.Length == 2 && value[0] is 'P' or 'p' && value[1] is >= '1' and <= '5')
        {
            priority = (Priority)(value[1] - '0');
            return true;
        }

        // Names only: Enum.TryParse would also take "7" or "-1".
        return !value.Any(char.IsDigit)
            && Enum.TryParse(value, ignoreCase: true, out priority)
            && Enum.IsDefined(priority);
    }

    private static SlaPolicyResponse ToResponse(SlaPolicy policy) => new(
        policy.Priority,
        PriorityLabel(policy.Priority),
        policy.FirstResponseMinutes,
        policy.ResolutionMinutes,
        policy.UsesBusinessHours,
        policy.AtRiskPercent);

    // ---------- Calendars ----------

    private static async Task<Ok<List<CalendarResponse>>> ListCalendarsAsync(TicketlineDbContext db) =>
        TypedResults.Ok(await LoadCalendarsAsync(db, db.BusinessCalendars));

    private static async Task<Results<Created<CalendarResponse>, ValidationProblem, ProblemHttpResult>> CreateCalendarAsync(
        CreateCalendarRequest request,
        TicketlineDbContext db,
        CalendarCacheSignal cache,
        IHolidayStore holidays,
        TimeProvider time)
    {
        var errors = new Dictionary<string, string[]>();
        var name = ValidateName(request.Name, errors);
        var timeZoneId = ValidateTimeZone(request.TimeZoneId, errors);
        var division = ValidateDivision(request.HolidayDivision, errors);
        var workDays = request.WorkDays is null ? WorkWeek.Weekdays : ValidateWorkDays(request.WorkDays, errors);
        var opensAt = request.OpensAt is null ? new TimeOnly(9, 0) : ValidateTime(request.OpensAt, "opensAt", errors);
        var closesAt = request.ClosesAt is null ? new TimeOnly(17, 0) : ValidateTime(request.ClosesAt, "closesAt", errors);
        CheckHours(opensAt, closesAt, errors);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await NameTakenAsync(db, name!, exceptId: null))
        {
            return DuplicateName(name!);
        }

        var calendar = new BusinessCalendar
        {
            Name = name!,
            TimeZoneId = timeZoneId!,
            HolidayDivision = division!,
            WorkDays = workDays!.Value,
            OpensAt = opensAt!.Value,
            ClosesAt = closesAt!.Value,
        };
        if (await TooShortForTargetsAsync(db, holidays, calendar, time.GetUtcNow()) is { } tooShort)
        {
            return tooShort;
        }

        db.BusinessCalendars.Add(calendar);
        if (!await TrySaveAsync(db))
        {
            return DuplicateName(name!);
        }

        cache.Invalidate();
        return TypedResults.Created($"/api/calendars/{calendar.Id}", (await LoadCalendarAsync(db, calendar.Id))!);
    }

    /// <summary>
    /// Changes a calendar. New due times (clocks started, resumed or retargeted from now on) count against the new
    /// hours straight away; clocks already running keep the due times they have stored until something recalculates
    /// them.
    /// </summary>
    private static async Task<Results<Ok<CalendarResponse>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateCalendarAsync(
        int id,
        UpdateCalendarRequest request,
        TicketlineDbContext db,
        CalendarCacheSignal cache,
        IHolidayStore holidays,
        TimeProvider time)
    {
        var calendar = await db.BusinessCalendars.FindAsync(id);
        if (calendar is null)
        {
            return TypedResults.NotFound();
        }

        var errors = new Dictionary<string, string[]>();
        var name = request.Name is null ? null : ValidateName(request.Name, errors);
        var timeZoneId = request.TimeZoneId is null ? null : ValidateTimeZone(request.TimeZoneId, errors);
        var division = request.HolidayDivision is null ? null : ValidateDivision(request.HolidayDivision, errors);
        var workDays = request.WorkDays is null ? calendar.WorkDays : ValidateWorkDays(request.WorkDays, errors);
        var opensAt = request.OpensAt is null ? calendar.OpensAt : ValidateTime(request.OpensAt, "opensAt", errors);
        var closesAt = request.ClosesAt is null ? calendar.ClosesAt : ValidateTime(request.ClosesAt, "closesAt", errors);
        CheckHours(opensAt, closesAt, errors);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (name is not null && await NameTakenAsync(db, name, exceptId: id))
        {
            return DuplicateName(name);
        }

        if (name is not null) calendar.Name = name;
        if (timeZoneId is not null) calendar.TimeZoneId = timeZoneId;
        if (division is not null) calendar.HolidayDivision = division;
        calendar.WorkDays = workDays!.Value;
        calendar.OpensAt = opensAt!.Value;
        calendar.ClosesAt = closesAt!.Value;

        var changesWorkingTime = request.TimeZoneId is not null || request.HolidayDivision is not null
            || request.WorkDays is not null || request.OpensAt is not null || request.ClosesAt is not null;
        if (changesWorkingTime && await TooShortForTargetsAsync(db, holidays, calendar, time.GetUtcNow()) is { } tooShort)
        {
            return tooShort; // nothing saved
        }

        if (!await TrySaveAsync(db))
        {
            return DuplicateName(name ?? calendar.Name);
        }

        cache.Invalidate();
        return TypedResults.Ok((await LoadCalendarAsync(db, id))!);
    }

    /// <summary>
    /// Bank holidays for a calendar's division between <c>from</c> and <c>to</c> (inclusive, yyyy-MM-dd). Defaults
    /// to today (in the calendar's time zone) through the same day in 12 months; at most three years at a time.
    /// </summary>
    private static async Task<Results<Ok<List<HolidayResponse>>, NotFound, ValidationProblem>> ListHolidaysAsync(
        int id,
        DateOnly? from,
        DateOnly? to,
        TicketlineDbContext db,
        TimeProvider time)
    {
        var calendar = await db.BusinessCalendars.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id);
        if (calendar is null)
        {
            return TypedResults.NotFound();
        }

        var start = from ?? Today(calendar.TimeZoneId, time);
        // Checked before any date arithmetic below, which would otherwise run past the last date there is.
        if (start > LatestHolidayStart)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["from"] = [$"Start on or before {LatestHolidayStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}."],
            });
        }

        var end = to ?? start.AddMonths(12);
        if (end < start)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["to"] = ["The end date has to be on or after the start date."],
            });
        }
        if (end > start.AddYears(HolidayRangeMaxYears))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["to"] = [$"Ask for {HolidayRangeMaxYears} years or less at a time."],
            });
        }

        // Read straight from the table rather than IHolidayStore, whose records don't say where a holiday came from.
        var holidays = await db.Holidays
            .AsNoTracking()
            .Where(h => h.Division == calendar.HolidayDivision && h.Date >= start && h.Date <= end)
            .OrderBy(h => h.Date)
            .Select(h => new HolidayResponse(h.Date, h.Title, h.Source))
            .ToListAsync();
        return TypedResults.Ok(holidays);
    }

    private static DateOnly Today(string timeZoneId, TimeProvider time)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var found) ? found : TimeZoneInfo.Utc;
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);
    }

    private static string? ValidateName(string? value, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors["name"] = ["This is required."];
            return null;
        }
        if (TextRules.HasControlCharacters(value))
        {
            errors["name"] = [TextRules.ControlCharactersMessage];
            return null;
        }

        var name = value.Trim();
        if (name.Length > CalendarNameMax)
        {
            errors["name"] = [$"Keep this to {CalendarNameMax} characters or fewer."];
            return null;
        }
        return name;
    }

    /// <summary>
    /// Accepts IANA zones only ("Europe/London"), which .NET resolves on both Linux and Windows. A Windows name such
    /// as "GMT Standard Time" would work on a Windows server but not in the Linux container.
    /// </summary>
    private static string? ValidateTimeZone(string? value, Dictionary<string, string[]> errors)
    {
        var id = value?.Trim();
        if (string.IsNullOrEmpty(id))
        {
            errors["timeZoneId"] = ["This is required."];
            return null;
        }
        if (id.Length > TimeZoneIdMax
            || !TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)
            || !zone.HasIanaId)
        {
            errors["timeZoneId"] = ["Choose a time zone from the list, such as Europe/London."];
            return null;
        }
        return id;
    }

    private static string? ValidateDivision(string? value, Dictionary<string, string[]> errors)
    {
        var division = value?.Trim();
        if (string.IsNullOrEmpty(division))
        {
            errors["holidayDivision"] = ["This is required."];
            return null;
        }
        if (!HolidayDivisions.All.Contains(division))
        {
            errors["holidayDivision"] = [$"Choose one of: {string.Join(", ", HolidayDivisions.All)}."];
            return null;
        }
        return division;
    }

    private static WorkWeek? ValidateWorkDays(string value, Dictionary<string, string[]> errors)
    {
        // Names only (comma separated for a mix); Enum.TryParse would also take a bare number.
        if (value.Any(char.IsDigit)
            || !Enum.TryParse<WorkWeek>(value, ignoreCase: true, out var days)
            || days == WorkWeek.None
            || (days & ~EveryDay) != 0)
        {
            errors["workDays"] = ["Choose at least one working day."];
            return null;
        }
        return days;
    }

    private static TimeOnly? ValidateTime(string value, string field, Dictionary<string, string[]> errors)
    {
        if (!TimeOnly.TryParseExact(value.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            errors[field] = ["Use a 24-hour time such as 09:00."];
            return null;
        }
        return parsed;
    }

    private static void CheckHours(TimeOnly? opensAt, TimeOnly? closesAt, Dictionary<string, string[]> errors)
    {
        if (opensAt is { } open && closesAt is { } close && open >= close)
        {
            errors["closesAt"] = ["Closing time has to be after opening time."];
        }
    }

    /// <summary>
    /// Refuses working hours that leave too little time for the longest business-hours target, since a ticket on them
    /// could never be given a due time. Null when the hours are fine.
    /// </summary>
    private static async Task<ValidationProblem?> TooShortForTargetsAsync(
        TicketlineDbContext db, IHolidayStore holidays, BusinessCalendar hours, DateTimeOffset now)
    {
        if (await LongestBusinessTargetAsync(db) is not { } longest)
        {
            return null;
        }

        var working = CalendarProvider.Build(hours, await holidays.ForDivisionAsync(hours.HolidayDivision, CancellationToken.None));
        var capacity = BusinessTime.Capacity(working, now).TotalMinutes;
        var target = Math.Max(longest.FirstResponseMinutes, longest.ResolutionMinutes);
        return target <= capacity
            ? null
            : TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["workDays"] = [$"These hours only fit about {Hours(capacity)} of work into two years, less than the {Hours(target)} "
                    + $"{PriorityLabel(longest.Priority)} tickets are given, so those could never fall due. "
                    + "Add days or hours, or shorten that target first."],
            });
    }

    private static Task<bool> NameTakenAsync(TicketlineDbContext db, string name, int? exceptId)
    {
        var lowered = name.ToLower();
        return db.BusinessCalendars.AnyAsync(c => c.Name.ToLower() == lowered && c.Id != exceptId);
    }

    private static async Task<bool> TrySaveAsync(TicketlineDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            return false;
        }
    }

    private static ProblemHttpResult DuplicateName(string name) => TypedResults.Problem(
        title: "That name is already used",
        detail: $"There are already working hours called \"{name}\". Choose another name.",
        statusCode: StatusCodes.Status409Conflict);

    private static async Task<CalendarResponse?> LoadCalendarAsync(TicketlineDbContext db, int id) =>
        (await LoadCalendarsAsync(db, db.BusinessCalendars.Where(c => c.Id == id))).SingleOrDefault();

    private static async Task<List<CalendarResponse>> LoadCalendarsAsync(TicketlineDbContext db, IQueryable<BusinessCalendar> calendars)
    {
        var rows = await calendars
            .AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new { Calendar = c, TeamCount = db.Teams.Count(t => t.CalendarId == c.Id) })
            .ToListAsync();

        return rows
            .Select(r => new CalendarResponse(
                r.Calendar.Id,
                r.Calendar.Name,
                r.Calendar.TimeZoneId,
                r.Calendar.HolidayDivision,
                r.Calendar.WorkDays,
                r.Calendar.OpensAt.ToString("HH:mm", CultureInfo.InvariantCulture),
                r.Calendar.ClosesAt.ToString("HH:mm", CultureInfo.InvariantCulture),
                r.TeamCount))
            .ToList();
    }
}
