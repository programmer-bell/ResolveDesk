namespace ResolveDesk.Domain.Tickets;

/// <summary>
/// Where a ticket is in its lifecycle. Values are stored as smallint.
/// </summary>
public enum TicketStatus
{
    New = 0,
    Assigned = 1,
    InProgress = 2,
    WaitingOnCustomer = 3,
    Resolved = 4,
    Closed = 5
}
