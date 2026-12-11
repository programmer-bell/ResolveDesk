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
}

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
