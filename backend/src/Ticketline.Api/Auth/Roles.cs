namespace Ticketline.Api.Auth;

public static class Roles
{
    /// <summary>Raises tickets and sees only their own.</summary>
    public const string Staff = "Staff";

    /// <summary>IT support: works tickets from everyone.</summary>
    public const string Agent = "Agent";

    /// <summary>Everything an agent can do, plus managing users and settings.</summary>
    public const string Admin = "Admin";
}

public static class Policies
{
    public const string AgentOrAdmin = nameof(AgentOrAdmin);
    public const string Admin = nameof(Admin);
}
