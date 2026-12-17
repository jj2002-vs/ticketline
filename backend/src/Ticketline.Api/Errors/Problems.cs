using Microsoft.AspNetCore.Http.HttpResults;

namespace Ticketline.Api.Errors;

/// <summary>Shorthands for the problem responses endpoints send.</summary>
public static class Problems
{
    /// <summary>A 400 validation problem with one message for one field: <c>{ "errors": { "status": ["…"] } }</c>.</summary>
    public static ValidationProblem Field(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
