namespace ResolveDesk.Domain.Tickets;

/// <summary>
/// Append-only ticket history. A null actor means the system did it.
/// </summary>
public sealed class TicketEvent
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public Guid? ActorId { get; set; }

    public TicketEventType Type { get; set; }

    public string? OldValue { get; set; }

    public string? NewValue { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
