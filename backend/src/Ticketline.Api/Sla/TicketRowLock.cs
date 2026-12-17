using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Data;

namespace Ticketline.Api.Sla;

public static class TicketRowLock
{
    /// <summary>
    /// Locks a ticket's row (<c>SELECT … FOR UPDATE</c>) until the caller's transaction ends. Everything that moves
    /// SLA clocks takes this lock before reading them (ticket, then clocks), so the sweep and ticket changes queue up
    /// behind each other instead of deadlocking. A plain row lock doesn't change xmin, so it never causes a false
    /// edit conflict.
    /// </summary>
    public static Task LockTicketRowAsync(this TicketlineDbContext db, int ticketId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT id FROM tickets WHERE id = {ticketId} FOR UPDATE", ct);
}
