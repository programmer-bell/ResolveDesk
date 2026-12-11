namespace ResolveDesk.Domain.Tickets;

public enum TicketEventType
{
    Created = 0,
    StatusChanged = 1,
    Assigned = 2,
    Claimed = 3,
    PriorityChanged = 4
}
