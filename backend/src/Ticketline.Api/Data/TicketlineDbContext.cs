using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;
using RoleNames = Ticketline.Api.Auth.Roles; // 'Roles' alone is the DbSet inherited from IdentityDbContext

namespace Ticketline.Api.Data;

public sealed class TicketlineDbContext(DbContextOptions<TicketlineDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();

    /// <summary>Keys that encrypt sign-in cookies, shared by every API instance and kept across restarts.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        ConfigureTickets(builder);

        // Plain table names instead of Identity's AspNet* defaults.
        // Columns become snake_case through UseSnakeCaseNamingConvention().
        builder.Entity<AppUser>(user =>
        {
            user.ToTable("users");
            user.Property(u => u.DisplayName).HasMaxLength(100);
            user.Property(u => u.Department).HasMaxLength(100);
        });
        builder.Entity<IdentityRole<Guid>>().ToTable("roles");
        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
        builder.Entity<DataProtectionKey>().ToTable("data_protection_keys");

        // Roles are part of the schema, so every environment has them. Fixed IDs and stamps
        // keep this data identical between migrations.
        builder.Entity<IdentityRole<Guid>>().HasData(
            Role("0b2f6c1e-5a8e-4c41-9a43-3c1c1d7a0001", RoleNames.Staff),
            Role("0b2f6c1e-5a8e-4c41-9a43-3c1c1d7a0002", RoleNames.Agent),
            Role("0b2f6c1e-5a8e-4c41-9a43-3c1c1d7a0003", RoleNames.Admin));
    }

    private static void ConfigureTickets(ModelBuilder builder)
    {
        builder.Entity<Category>(category =>
        {
            category.ToTable("categories");
            category.Property(c => c.Id).ValueGeneratedNever();
            category.Property(c => c.Name).HasMaxLength(50);
            category.HasIndex(c => c.Name).IsUnique();
            category.HasData(
                new Category { Id = 1, Name = "Hardware" },
                new Category { Id = 2, Name = "Software" },
                new Category { Id = 3, Name = "Network" },
                new Category { Id = 4, Name = "Accounts & access" },
                new Category { Id = 5, Name = "Email" },
                new Category { Id = 6, Name = "Printing" },
                new Category { Id = 7, Name = "Other" });
        });

        builder.Entity<Ticket>(ticket =>
        {
            ticket.ToTable("tickets");

            // Ticket numbers start at 1001 so references look like TL-1001, not TL-1.
            ticket.Property(t => t.Id).UseIdentityAlwaysColumn().HasIdentityOptions(startValue: 1001);

            ticket.Property(t => t.Title).HasMaxLength(200);
            ticket.Property(t => t.Description).HasMaxLength(5000);
            ticket.Property(t => t.AffectedDevice).HasMaxLength(100);
            ticket.Property(t => t.Department).HasMaxLength(100);
            ticket.Property(t => t.Location).HasMaxLength(100);
            ticket.Property(t => t.Resolution).HasMaxLength(2000);

            // Readable values in the database; priority stays numeric so it sorts P1 → P5.
            ticket.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            ticket.Property(t => t.Impact).HasConversion<string>().HasMaxLength(10);
            ticket.Property(t => t.Urgency).HasConversion<string>().HasMaxLength(10);

            ticket.Property(t => t.Version).IsRowVersion();

            ticket.HasOne(t => t.Category).WithMany().HasForeignKey(t => t.CategoryId).OnDelete(DeleteBehavior.Restrict);
            ticket.HasOne(t => t.Requester).WithMany().HasForeignKey(t => t.RequesterId).OnDelete(DeleteBehavior.Restrict);
            ticket.HasOne(t => t.Assignee).WithMany().HasForeignKey(t => t.AssigneeId).OnDelete(DeleteBehavior.SetNull);

            ticket.HasIndex(t => t.Status);
            ticket.HasIndex(t => t.RequesterId);
            ticket.HasIndex(t => t.AssigneeId);
        });

        builder.Entity<TicketComment>(comment =>
        {
            comment.ToTable("ticket_comments");
            comment.Property(c => c.Id).UseIdentityAlwaysColumn();
            comment.Property(c => c.Body).HasMaxLength(5000);
            comment.Ignore(c => c.IsDeleted);

            comment.HasOne(c => c.Ticket).WithMany().HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Cascade);
            comment.HasOne(c => c.Author).WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);

            // Threads are always read for one ticket, oldest first.
            comment.HasIndex(c => new { c.TicketId, c.CreatedAt });
        });
    }

    private static IdentityRole<Guid> Role(string id, string name) => new()
    {
        Id = Guid.Parse(id),
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = id,
    };
}
