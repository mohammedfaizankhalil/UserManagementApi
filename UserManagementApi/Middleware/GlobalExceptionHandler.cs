using  Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace UserManagementApi.Middleware;

public class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;
    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        //1. Log the full internal exception and stack trace on the server
        _logger.LogError(
            exception,
            "An unhandled exception occurred while processing {Method} {Path}",
            httpContext.Request.Method,
            httpContext.Request.Path);

        //2. Map insfrastructure exceptions to safe HTTP status codes
        var (stausCode, title, detail) = exception switch
        {
            NpgsqlException =>(
             StatusCodes.Status503ServiceUnavailable,
                "Database Unavailable",
                "The database is currently unavailable. Please try again later."
            ),
            _ =>(
                StatusCodes.Status500InternalServerError,
                "Internal Server Error",
                "An unexpected error occurred. Please try again later."
            )
        };

        //3. Build strandardized RFC 9457 ProblemDetails payload
        var problemDetails = new ProblemDetails
        {
            Status = stausCode,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path
        };
        //4. Add traceId to the ProblemDetails extensions for correlation
        problemDetails.Extensions["traceId"] = httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = stausCode;
        await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);

        // 5. Return true to indicate that the exception has been handled
        return true;
    }
}