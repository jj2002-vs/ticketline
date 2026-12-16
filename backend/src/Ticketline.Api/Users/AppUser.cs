using Microsoft.AspNetCore.Identity;

namespace Ticketline.Api.Users;

/// <summary>A person who can sign in: staff raising tickets, IT agents or admins.</summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public required string DisplayName { get; set; }

    /// <summary>Where the person works, e.g. "Finance" or "Ward 7".</summary>
    public string? Department { get; set; }
}
