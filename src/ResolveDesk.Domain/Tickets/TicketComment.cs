namespace ResolveDesk.Domain.Tickets;

/// <summary>
/// A conversation entry on a ticket. Internal notes are added in phase 5.2.
/// </summary>
public sealed class TicketComment
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public Guid AuthorId { get; set; }

    public string Body { get; set; } = string.Empty;

    public bool IsInternal { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
