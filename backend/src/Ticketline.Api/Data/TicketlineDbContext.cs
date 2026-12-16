using Microsoft.EntityFrameworkCore;

namespace Ticketline.Api.Data;

public sealed class TicketlineDbContext(DbContextOptions<TicketlineDbContext> options) : DbContext(options)
{
    // Tables (users, tickets, comments...) and the first migration arrive in M1.
}
