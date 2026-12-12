using ResolveDesk.Application.Categories;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Application.Users;

namespace ResolveDesk.Web;

/// <summary>
/// One ProblemDetails shape for every API error. Endpoints map their result to this helper
/// instead of picking their own status codes and bodies, so clients see a consistent contract.
/// </summary>
public static class ApiErrors
{
    public static IResult Validation(IReadOnlyList<string> errors, string field = "request") =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = errors.ToArray() });

    public static IResult Validation(IDictionary<string, string[]> errors) =>
        TypedResults.ValidationProblem(errors);

    public static IResult Unauthorized(string? detail = null) =>
        TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Unauthorized", detail: detail);

    public static IResult Forbidden(string? detail = null) =>
        TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden", detail: detail);

    public static IResult NotFound(string? detail = null) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: detail);

    public static IResult Conflict(string? detail = null, IReadOnlyList<string>? errors = null) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Conflict",
            detail: detail,
            extensions: errors is null
                ? null
                : new Dictionary<string, object?> { ["errors"] = errors.ToArray() });

    public static IResult TooManyRequests() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Too many requests. Try again later.");

    public static IResult ServerError() =>
        TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Unexpected error.");

    /// <summary>A null result means success; the caller returns its own 200/204/201 response.</summary>
    public static IResult? From(TicketActionResult result) => result.Status switch
    {
        TicketActionStatus.Success => null,
        TicketActionStatus.NotFound => NotFound(result.Errors.FirstOrDefault()),
        TicketActionStatus.Forbidden => Forbidden(result.Errors.FirstOrDefault()),
        TicketActionStatus.InvalidTransition => Conflict(result.Errors.FirstOrDefault(), result.Errors),
        TicketActionStatus.ValidationFailed => Validation(result.Errors, "ticket"),
        TicketActionStatus.Conflict => Conflict(result.Errors.FirstOrDefault(), result.Errors),
        _ => ServerError()
    };

    public static IResult? From(CategoryResult result) => result.Status switch
    {
        CategoryResultStatus.Success => null,
        CategoryResultStatus.NotFound => NotFound(result.Errors.FirstOrDefault()),
        CategoryResultStatus.ValidationFailed => Validation(result.Errors, "category"),
        _ => ServerError()
    };

    public static IResult? From(AgentResult result) => result.Status switch
    {
        AgentResultStatus.Success => null,
        AgentResultStatus.NotFound => NotFound(result.Errors.FirstOrDefault()),
        AgentResultStatus.ValidationFailed => Validation(result.Errors, "agent"),
        _ => ServerError()
    };
}
