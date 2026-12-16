using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Users;
using RoleNames = Ticketline.Api.Auth.Roles; // 'Roles' alone is the DbSet inherited from IdentityDbContext

namespace Ticketline.Api.Data;

public sealed class TicketlineDbContext(DbContextOptions<TicketlineDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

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

        // Roles are part of the schema, so every environment has them. Fixed IDs and stamps
        // keep this data identical between migrations.
        builder.Entity<IdentityRole<Guid>>().HasData(
            Role("0b2f6c1e-5a8e-4c41-9a43-3c1c1d7a0001", RoleNames.Staff),
            Role("0b2f6c1e-5a8e-4c41-9a43-3c1c1d7a0002", RoleNames.Agent),
            Role("0b2f6c1e-5a8e-4c41-9a43-3c1c1d7a0003", RoleNames.Admin));
    }

    private static IdentityRole<Guid> Role(string id, string name) => new()
    {
        Id = Guid.Parse(id),
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = id,
    };
}
