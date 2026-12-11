namespace ResolveDesk.Domain.Tickets;

/// <summary>
/// Ticket urgency. Values are stored as smallint and ordered from most to least urgent.
/// </summary>
public enum Priority
{
    Urgent = 1,
    High = 2,
    Normal = 3,
    Low = 4
}
