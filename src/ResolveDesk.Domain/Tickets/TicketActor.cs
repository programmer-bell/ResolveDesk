namespace ResolveDesk.Domain.Tickets;

/// <summary>
/// Who is trying to change a ticket. Keeping roles as flags lets Domain stay free of Identity.
/// </summary>
public sealed record TicketActor(Guid UserId, bool IsAgent, bool IsAdmin)
{
    public static TicketActor System { get; } = new(Guid.Empty, false, false);

    public bool IsStaff => IsAgent || IsAdmin;

    public bool IsSystem => this == System;
}
