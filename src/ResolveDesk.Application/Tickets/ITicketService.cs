using ResolveDesk.Domain.Tickets;

namespace ResolveDesk.Application.Tickets;

/// <summary>
/// Ticket use cases shared by the API endpoints and the Blazor pages.
/// </summary>
public interface ITicketService
{
    Task<CreateTicketResult> CreateTicketAsync(
        Guid customerId,
        CreateTicketRequest request,
        CancellationToken cancellationToken);

    Task<TicketListResult> ListTicketsAsync(
        TicketViewer viewer,
        TicketQuery query,
        CancellationToken cancellationToken);

    Task<TicketDetails?> GetTicketAsync(
        Guid ticketId,
        TicketViewer viewer,
        CancellationToken cancellationToken);

    Task<TicketActionResult> ClaimTicketAsync(
        Guid ticketId,
        TicketActor actor,
        CancellationToken cancellationToken);

    Task<TicketActionResult> AssignTicketAsync(
        Guid ticketId,
        Guid assigneeId,
        TicketActor actor,
        CancellationToken cancellationToken);

    Task ReleaseAssigneeAsync(
        Guid agentId,
        Guid? actorId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TicketCommentDto>?> GetCommentsAsync(
        Guid ticketId,
        TicketViewer viewer,
        CancellationToken cancellationToken);

    Task<TicketActionResult> AddPublicCommentAsync(
        Guid ticketId,
        TicketActor actor,
        string? body,
        CancellationToken cancellationToken);

    Task<TicketActionResult> AddInternalNoteAsync(
        Guid ticketId,
        TicketActor actor,
        string? body,
        CancellationToken cancellationToken);

    Task<TicketActionResult> ChangeStatusAsync(
        Guid ticketId,
        TicketStatus targetStatus,
        TicketActor actor,
        CancellationToken cancellationToken);

    Task<TicketActionResult> ChangePriorityAsync(
        Guid ticketId,
        Priority priority,
        TicketActor actor,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TicketEventDto>?> GetEventsAsync(
        Guid ticketId,
        TicketViewer viewer,
        CancellationToken cancellationToken);
}

public sealed record TicketEventDto(
    Guid Id,
    Guid? ActorId,
    TicketEventType Type,
    string? OldValue,
    string? NewValue,
    DateTimeOffset CreatedAt);

public sealed record TicketCommentDto(
    Guid Id,
    Guid AuthorId,
    string AuthorDisplayName,
    bool IsInternal,
    string Body,
    DateTimeOffset CreatedAt);

public enum TicketActionStatus
{
    Success,
    NotFound,
    Forbidden,
    InvalidTransition,
    ValidationFailed,
    Conflict
}

public sealed record TicketActionResult(
    TicketActionStatus Status,
    IReadOnlyList<string> Errors)
{
    public bool Succeeded => Status == TicketActionStatus.Success;

    public static TicketActionResult Success() => new(TicketActionStatus.Success, []);

    public static TicketActionResult Failure(TicketActionStatus status, string error) =>
        new(status, [error]);
}

/// <summary>
/// Who is looking. Customers only see their own tickets; agents and admins see all.
/// </summary>
public sealed record TicketViewer(Guid UserId, bool CanSeeAllTickets);

public sealed record TicketQuery(
    string? Search = null,
    TicketStatus? Status = null,
    Priority? Priority = null,
    Guid? CategoryId = null,
    Guid? AssigneeId = null,
    int Page = 1,
    int PageSize = 20)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
}

public sealed record TicketSummary(
    Guid Id,
    long Number,
    string Title,
    TicketStatus Status,
    Priority Priority,
    string CategoryName,
    string CustomerDisplayName,
    string? AssigneeDisplayName,
    DateTimeOffset CreatedAt);

public sealed record TicketListResult(
    IReadOnlyList<TicketSummary> Items,
    int Page,
    int PageSize,
    int TotalCount)
{
    public int TotalPages => TotalCount == 0 ? 0 : (TotalCount + PageSize - 1) / PageSize;
}

public sealed record TicketDetails(
    Guid Id,
    long Number,
    string Title,
    string Description,
    TicketStatus Status,
    Priority Priority,
    Guid CategoryId,
    string CategoryName,
    Guid CustomerId,
    string CustomerDisplayName,
    Guid? AssigneeId,
    string? AssigneeDisplayName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset FirstResponseDueAt,
    DateTimeOffset ResolutionDueAt,
    DateTimeOffset? FirstRespondedAt,
    DateTimeOffset? ResolvedAt,
    DateTimeOffset? ClosedAt);

public sealed record CreateTicketRequest(Guid CategoryId, string? Title, string? Description);

public enum CreateTicketStatus
{
    Success,
    ValidationFailed
}

public sealed record CreateTicketResult(
    CreateTicketStatus Status,
    Guid? TicketId,
    long? Number,
    IReadOnlyList<string> Errors)
{
    public bool Succeeded => Status == CreateTicketStatus.Success;

    public static CreateTicketResult Success(Guid ticketId, long number) =>
        new(CreateTicketStatus.Success, ticketId, number, []);

    public static CreateTicketResult ValidationFailure(IReadOnlyList<string> errors) =>
        new(CreateTicketStatus.ValidationFailed, null, null, errors);
}
