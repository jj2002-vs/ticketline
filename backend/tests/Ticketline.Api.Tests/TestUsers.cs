using System.Net.Http.Json;

namespace Ticketline.Api.Tests;

/// <summary>The demo accounts seeded into the test database.</summary>
public static class TestUsers
{
    public const string Password = "Demo#Password1";
    public const string Staff = "staff@ticketline.test";
    public const string Agent = "agent@ticketline.test";
    public const string Admin = "admin@ticketline.test";

    public static Task<HttpResponseMessage> LoginAsync(this HttpClient client, string email, string password = Password) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password });
}
