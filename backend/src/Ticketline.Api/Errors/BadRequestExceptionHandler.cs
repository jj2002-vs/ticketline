using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Ticketline.Api.Errors;

/// <summary>
/// Answers a request the framework couldn't read (a query value of the wrong type, malformed JSON, a body over
/// the size limit) with the 4xx problem response it deserves, in every environment. In Development, minimal APIs
/// throw <see cref="BadHttpRequestException"/> for these so the cause is easy to see, and without this handler
/// the exception handler would report it as a 500. Outside Development the framework already answers 400; this
/// keeps the two the same. The exception message is only included in Development.
/// </summary>
public sealed partial class BadRequestExceptionHandler(
    IProblemDetailsService problemDetails,
    IHostEnvironment environment,
    ILogger<BadRequestExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not BadHttpRequestException badRequest || httpContext.Response.HasStarted)
        {
            return false;
        }

        LogBadRequest(logger, badRequest.StatusCode, badRequest.Message);

        httpContext.Response.StatusCode = badRequest.StatusCode;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails
            {
                Status = badRequest.StatusCode,
                Detail = environment.IsDevelopment() ? badRequest.Message : null,
            },
        });
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Refused a request the API couldn't read ({StatusCode}): {Reason}")]
    private static partial void LogBadRequest(ILogger logger, int statusCode, string reason);
}
