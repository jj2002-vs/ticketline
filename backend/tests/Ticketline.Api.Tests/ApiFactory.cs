using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Ticketline.Api.Tests;

/// <summary>
/// Starts the API in memory in a "Testing" environment, so nothing from
/// appsettings.Development.json (local database, auto-migrate, demo users) is picked up.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Testing");
}
