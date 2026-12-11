using ResolveDesk.Domain.Sla;
using ResolveDesk.Domain.Tickets;

namespace ResolveDesk.UnitTests;

public class TicketWorkflowTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid CustomerId = Guid.CreateVersion7();
    private static readonly Guid AgentId = Guid.CreateVersion7();
    private static readonly Guid OtherAgentId = Guid.CreateVersion7();
    private static readonly TicketActor Customer = new(CustomerId, false, false);
    private static readonly TicketActor Agent = new(AgentId, true, false);
    private static readonly TicketActor OtherAgent = new(OtherAgentId, true, false);
    private static readonly TicketActor Admin = new(Guid.CreateVersion7(), false, true);

    [Fact]
    public void Agent_can_claim_an_unassigned_new_ticket()
    {
        var ticket = NewTicket(TicketStatus.New);

        Assert.True(TicketWorkflow.IsAllowed(ticket, TicketTransition.Claim, Agent, Now));
        Assert.True(TicketWorkflow.IsAllowed(ticket, TicketTransition.Claim, Admin, Now));
        Assert.False(TicketWorkflow.IsAllowed(ticket, TicketTransition.Claim, Customer, Now));
    }

    [Fact]
    public void Only_an_admin_can_assign_and_closed_is_final()
    {
        var ticket = NewTicket(TicketStatus.Assigned, AgentId);

        Assert.True(TicketWorkflow.IsAllowed(ticket, TicketTransition.Assign, Admin, Now));
        Assert.False(TicketWorkflow.IsAllowed(ticket, TicketTransition.Assign, Agent, Now));

        var closed = NewTicket(TicketStatus.Closed, AgentId);
        Assert.False(TicketWorkflow.IsAllowed(closed, TicketTransition.Assign, Admin, Now));
    }

    [Fact]
    public void Assignee_moves_the_ticket_through_work()
    {
        var assigned = NewTicket(TicketStatus.Assigned, AgentId);
        var inProgress = NewTicket(TicketStatus.InProgress, AgentId);
        var waiting = NewTicket(TicketStatus.WaitingOnCustomer, AgentId);

        Assert.True(TicketWorkflow.IsAllowed(assigned, TicketTransition.StartWork, Agent, Now));
        Assert.False(TicketWorkflow.IsAllowed(assigned, TicketTransition.StartWork, OtherAgent, Now));

        Assert.True(TicketWorkflow.IsAllowed(inProgress, TicketTransition.WaitOnCustomer, Agent, Now));
        Assert.False(TicketWorkflow.IsAllowed(inProgress, TicketTransition.WaitOnCustomer, OtherAgent, Now));

        Assert.True(TicketWorkflow.IsAllowed(waiting, TicketTransition.Resume, Agent, Now));
        Assert.False(TicketWorkflow.IsAllowed(waiting, TicketTransition.Resume, OtherAgent, Now));
    }

    [Fact]
    public void Resolve_needs_a_public_comment()
    {
        var ticket = NewTicket(TicketStatus.InProgress, AgentId);

        Assert.False(TicketWorkflow.IsAllowed(ticket, TicketTransition.Resolve, Agent, Now));
        Assert.True(TicketWorkflow.IsAllowed(ticket, TicketTransition.Resolve, Agent, Now, hasPublicComment: true));
        Assert.False(TicketWorkflow.IsAllowed(ticket, TicketTransition.Resolve, OtherAgent, Now, hasPublicComment: true));
    }

    [Fact]
    public void Customer_can_reopen_within_72_hours_and_can_close_new_or_resolved()
    {
        var resolvedNow = NewTicket(TicketStatus.Resolved, AgentId, resolvedAt: Now.AddHours(-1));
        var resolvedOld = NewTicket(TicketStatus.Resolved, AgentId, resolvedAt: Now.AddHours(-73));

        Assert.True(TicketWorkflow.IsAllowed(resolvedNow, TicketTransition.Reopen, Customer, Now));
        Assert.False(TicketWorkflow.IsAllowed(resolvedOld, TicketTransition.Reopen, Customer, Now));
        Assert.False(TicketWorkflow.IsAllowed(resolvedNow, TicketTransition.Reopen, Agent, Now));

        Assert.True(TicketWorkflow.IsAllowed(resolvedNow, TicketTransition.Close, Customer, Now));
        Assert.True(TicketWorkflow.IsAllowed(NewTicket(TicketStatus.New), TicketTransition.Close, Customer, Now));
        Assert.False(TicketWorkflow.IsAllowed(NewTicket(TicketStatus.New), TicketTransition.Close, Agent, Now));
        Assert.True(TicketWorkflow.IsAllowed(resolvedOld, TicketTransition.Close, TicketActor.System, Now));
        Assert.False(TicketWorkflow.IsAllowed(resolvedNow, TicketTransition.Close, TicketActor.System, Now));
    }

    private static Ticket NewTicket(
        TicketStatus status,
        Guid? assigneeId = null,
        DateTimeOffset? resolvedAt = null)
    {
        var ticket = Ticket.Create(
            "Printer is broken",
            "The office printer refuses to print anything.",
            Guid.CreateVersion7(),
            CustomerId,
            Now,
            new SlaPolicy { Priority = Priority.Normal, FirstResponseMinutes = 480, ResolutionMinutes = 4320 });

        ticket.Status = status;
        ticket.AssigneeId = assigneeId;
        ticket.ResolvedAt = resolvedAt;
        return ticket;
    }
}
