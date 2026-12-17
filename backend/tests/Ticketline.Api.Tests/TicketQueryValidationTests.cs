using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Ticketline.Api.Tickets;
using static Ticketline.Api.Tests.TicketTestHelpers;

namespace Ticketline.Api.Tests;

/// <summary>How the ticket list reads its filters, and what a request the API can't read gets back.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TicketQueryValidationTests(PostgresApiFactory factory)
{
    // ---------- Status and priority lists ----------

    [Theory]
    [InlineData("status=New&status=Open")]
    [InlineData("status=New,Open")]
    [InlineData("status=new,%20OPEN")]
    [InlineData("status=New,Open&status=Open")]
    public async Task Statuses_can_be_repeated_or_comma_separated(string statusQuery)
    {
        var token = Token();
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var stillNew = await staff.RaiseAsync($"New one {token}");
        var opened = await agent.MoveAsync(await staff.RaiseAsync($"Opened one {token}"), TicketStatus.Open);
        var pending = await agent.MoveAsync(await agent.MoveAsync(await staff.RaiseAsync($"Pending one {token}"), TicketStatus.Open), TicketStatus.Pending);

        var found = await agent.ListAsync($"search={token}&{statusQuery}");

        Assert.Equal([opened.Id, stillNew.Id], found.Items.Select(t => t.Id).Order().Reverse());
        Assert.DoesNotContain(found.Items, t => t.Id == pending.Id);
    }

    [Fact]
    public async Task Priorities_can_be_comma_separated()
    {
        var token = Token();
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);
        var urgent = await staff.RaiseAsync($"Urgent {token}", Urgency.High);
        var calm = await staff.RaiseAsync($"Calm {token}", Urgency.Low);
        Assert.NotEqual(urgent.Priority, calm.Priority);

        var both = await agent.ListAsync($"search={token}&priority={urgent.Priority},{calm.Priority}");
        var one = await agent.ListAsync($"search={token}&priority={urgent.Priority.ToString().ToLowerInvariant()}");

        Assert.Equal(2, both.TotalCount);
        Assert.Equal([urgent.Id], one.Items.Select(t => t.Id));
    }

    [Fact]
    public async Task An_empty_status_parameter_means_no_filter()
    {
        var token = Token();
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        await staff.RaiseAsync($"Any {token}");

        var found = await staff.ListAsync($"search={token}&status=");

        Assert.Equal(1, found.TotalCount);
    }

    [Theory]
    [InlineData("status=Bogus", "status")]
    [InlineData("status=New,Bogus", "status")]
    [InlineData("status=1", "status")]          // enum parsing would accept a number
    [InlineData("status=New%7COpen", "status")] // and these aren't "or"
    [InlineData("priority=Urgent", "priority")]
    [InlineData("priority=3", "priority")]
    [InlineData("priority=High,P1", "priority")]
    public async Task Unknown_statuses_and_priorities_are_refused(string query, string field)
    {
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        var response = await agent.GetAsync($"/api/tickets?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadJsonAsync<ValidationProblemDetails>();
        Assert.Equal([field], problem.Errors.Keys);
        Assert.StartsWith("Use one or more of:", problem.Errors[field].Single());
    }

    // ---------- Sorting by due time ----------

    [Fact]
    public async Task Only_IT_staff_can_sort_by_due_time()
    {
        using var staff = await factory.SignInAsync(TestUsers.Staff);
        using var agent = await factory.SignInAsync(TestUsers.Agent);

        var staffResponse = await staff.GetAsync("/api/tickets?sort=due");
        var agentResponse = await agent.GetAsync("/api/tickets?sort=due");

        Assert.Equal(HttpStatusCode.BadRequest, staffResponse.StatusCode);
        var problem = await staffResponse.ReadJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["Only IT staff can sort by due time."], problem.Errors["sort"]);
        Assert.Equal(HttpStatusCode.OK, agentResponse.StatusCode);
    }

    // ---------- Requests the framework can't read ----------

    public static TheoryData<bool, string> UnreadableQueries => new()
    {
        { false, "/api/tickets?teamId=abc" },
        { false, "/api/tickets?page=two" },
        { true, "/api/tickets?teamId=abc" },
        { true, "/api/tickets?page=two" },
    };

    [Theory]
    [MemberData(nameof(UnreadableQueries))]
    public async Task A_query_value_of_the_wrong_type_is_a_400_problem(bool throwOnBadRequest, string url)
    {
        await using var app = AppThatThrowsOnBadRequests(throwOnBadRequest);
        using var agent = await app.SignInAsync(TestUsers.Agent);

        var response = await agent.GetAsync(url);

        await AssertBadRequestProblemAsync(response);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Malformed_JSON_is_a_400_problem(bool throwOnBadRequest)
    {
        await using var app = AppThatThrowsOnBadRequests(throwOnBadRequest);
        using var staff = await app.SignInAsync(TestUsers.Staff);

        var response = await staff.PostAsync("/api/tickets",
            new StringContent("{\"title\": \"Printer", Encoding.UTF8, "application/json"));

        await AssertBadRequestProblemAsync(response);
    }

    /// <summary>
    /// Development turns on <see cref="RouteHandlerOptions.ThrowOnBadRequest"/>, which used to reach the exception
    /// handler as a 500. Switching it on here reproduces that without the rest of the Development settings.
    /// </summary>
    private WebApplicationFactory<Program> AppThatThrowsOnBadRequests(bool throwOnBadRequest) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = throwOnBadRequest)));

    private static async Task AssertBadRequestProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(StatusCodes.Status400BadRequest, problem!.Status);
        Assert.False(string.IsNullOrEmpty(problem.Title));
        Assert.Null(problem.Detail); // the exception's message is only shown in Development
    }
}
