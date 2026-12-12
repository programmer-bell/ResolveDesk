using Microsoft.AspNetCore.Diagnostics;

namespace ResolveDesk.Web;

/// <summary>
/// Turns unhandled API exceptions into the same ProblemDetails shape as expected errors.
/// Returning false for UI paths lets the normal error pages deal with those instead.
/// </summary>
public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (!context.Request.Path.StartsWithSegments("/api"))
        {
            return false;
        }

        logger.LogError(
            exception,
            "Unhandled error while serving {Method} {Path}",
            context.Request.Method,
            context.Request.Path);
        await ApiErrors.ServerError().ExecuteAsync(context);
        return true;
    }
}
