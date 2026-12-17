using System.Net;
using System.Net.Http.Json;

namespace Ticketline.Api.Tests;

public sealed class StatusEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Status_returns_api_name_and_version_without_signing_in()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/status");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var status = await response.Content.ReadFromJsonAsync<StatusResponse>();
        Assert.NotNull(status);
        Assert.Equal("Ticketline API", status.Name);
        Assert.Equal("0.3.0", status.Version);
    }
}
