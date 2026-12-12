namespace ResolveDesk.Domain.Tickets;

/// <summary>
/// The status rules from docs/FEATURES.md section 4. Any other transition is rejected.
/// </summary>
public static class TicketWorkflow
{
    public static readonly TimeSpan ReopenWindow = TimeSpan.FromHours(72);

    public static bool IsAllowed(
        Ticket ticket,
        TicketTransition transition,
        TicketActor actor,
        DateTimeOffset now,
        bool hasPublicComment = false) =>
        transition switch
        {
            TicketTransition.Claim =>
                ticket.Status == TicketStatus.New && ticket.AssigneeId is null && actor.IsStaff,
            TicketTransition.Assign =>
                actor.IsAdmin && ticket.Status != TicketStatus.Closed,
            TicketTransition.StartWork =>
                ticket.Status == TicketStatus.Assigned && CanActAsAssignee(ticket, actor),
            TicketTransition.WaitOnCustomer =>
                ticket.Status == TicketStatus.InProgress && CanActAsAssignee(ticket, actor),
            TicketTransition.Resume =>
                ticket.Status == TicketStatus.WaitingOnCustomer && CanActAsAssignee(ticket, actor),
            TicketTransition.Resolve =>
                ticket.Status == TicketStatus.InProgress && CanActAsAssignee(ticket, actor) && hasPublicComment,
            TicketTransition.Reopen =>
                ticket.Status == TicketStatus.Resolved && actor.UserId == ticket.CustomerId && IsWithinReopenWindow(ticket, now),
            TicketTransition.Close =>
                CanClose(ticket, actor, now),
            _ => false
        };

    /// <summary>Only the assignee or an admin may change urgency. Closed is final.</summary>
    public static bool CanChangePriority(Ticket ticket, TicketActor actor) =>
        ticket.Status != TicketStatus.Closed && CanActAsAssignee(ticket, actor);

    public static bool CanActAsAssignee(Ticket ticket, TicketActor actor) =>
        actor.IsAdmin || (ticket.AssigneeId is { } assigneeId && assigneeId == actor.UserId);

    private static bool IsWithinReopenWindow(Ticket ticket, DateTimeOffset now) =>
        ticket.ResolvedAt is { } resolvedAt && now - resolvedAt <= ReopenWindow;

    private static bool CanClose(Ticket ticket, TicketActor actor, DateTimeOffset now)
    {
        if (actor.UserId == ticket.CustomerId
            && ticket.Status is TicketStatus.New or TicketStatus.Resolved)
        {
            return true;
        }

        // The auto-close job acts as the system after the 72 hour window (phase 6.3).
        return actor.IsSystem
            && ticket.Status == TicketStatus.Resolved
            && ticket.ResolvedAt is { } resolvedAt
            && now - resolvedAt >= ReopenWindow;
    }
}
