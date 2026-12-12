using ResolveDesk.Domain.Sla;
using ResolveDesk.Domain.Tickets;

namespace ResolveDesk.UnitTests;

public class SlaDeadlineTests
{
    private static readonly DateTimeOffset Created = new(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid CustomerId = Guid.CreateVersion7();
    private static readonly Guid AgentId = Guid.CreateVersion7();
    private static readonly SlaPolicy Normal = new()
    {
        Priority = Priority.Normal, FirstResponseMinutes = 480, ResolutionMinutes = 4320
    };
    private static readonly SlaPolicy Urgent = new()
    {
        Priority = Priority.Urgent, FirstResponseMinutes = 60, ResolutionMinutes = 480
    };

    [Fact]
    public void Deadlines_are_creation_plus_target_plus_paused_seconds()
    {
        Assert.Equal(Created.AddHours(9), SlaDeadlines.FirstResponse(Created, 480, 3600));
        Assert.Equal(Created.AddDays(4), SlaDeadlines.Resolution(Created, 4320, 86400));
    }

    [Fact]
    public void Create_uses_the_normal_policy_for_both_deadlines()
    {
        var ticket = NewTicket();

        Assert.Equal(Priority.Normal, ticket.Priority);
        Assert.Equal(Created.AddHours(8), ticket.FirstResponseDueAt);
        Assert.Equal(Created.AddDays(3), ticket.ResolutionDueAt);
        Assert.Equal(0, ticket.PausedSeconds);
    }

    [Fact]
    public void Pause_then_resume_moves_both_deadlines_forward()
    {
        var ticket = NewTicket();
        var pauseStart = Created.AddHours(1);
        var resume = pauseStart.AddMinutes(90);

        ticket.Pause(pauseStart);
        ticket.Pause(pauseStart.AddMinutes(30)); // a second pause does not restart the clock
        ticket.Resume(resume);

        Assert.Equal(5400, ticket.PausedSeconds);
        Assert.Null(ticket.PausedAt);
        Assert.Equal(Created.AddHours(8).AddMinutes(90), ticket.FirstResponseDueAt);
        Assert.Equal(Created.AddDays(3).AddMinutes(90), ticket.ResolutionDueAt);
    }

    [Fact]
    public void Priority_change_recalculates_from_creation_plus_all_paused_time()
    {
        var ticket = NewTicket();
        ticket.Pause(Created.AddHours(2)); // waiting on the customer
        var changedAt = Created.AddHours(5); // three hours of that pause have elapsed

        ticket.ChangePriority(Priority.Urgent, Urgent, changedAt);

        Assert.Equal(Priority.Urgent, ticket.Priority);
        Assert.Equal(10800, ticket.PausedSeconds);
        Assert.Equal(Created.AddHours(4), ticket.FirstResponseDueAt); // 1 h target + 3 h paused
        Assert.Equal(Created.AddHours(11), ticket.ResolutionDueAt); // 8 h target + 3 h paused
        Assert.Equal(changedAt, ticket.PausedAt); // still paused; the three hours are not counted twice

        ticket.Resume(changedAt.AddHours(1));

        Assert.Equal(14400, ticket.PausedSeconds);
        Assert.Equal(Created.AddHours(5), ticket.FirstResponseDueAt);
        Assert.Equal(Created.AddHours(12), ticket.ResolutionDueAt);
    }

    [Fact]
    public void Time_spent_resolved_does_not_count_against_the_resolution_clock()
    {
        var ticket = NewTicket();
        ticket.Pause(Created.AddHours(1)); // resolved
        ticket.Resume(Created.AddHours(73)); // reopened after 72 hours

        Assert.Equal(72 * 3600, ticket.PausedSeconds);
        Assert.Equal(Created.AddDays(6), ticket.ResolutionDueAt);
        Assert.True(ticket.ResolutionDueAt > Created.AddHours(73));
    }

    [Fact]
    public void Only_the_assignee_or_an_admin_can_change_priority_and_closed_is_final()
    {
        var ticket = NewTicket();
        ticket.Status = TicketStatus.Assigned;
        ticket.AssigneeId = AgentId;

        Assert.True(TicketWorkflow.CanChangePriority(ticket, new TicketActor(AgentId, true, false)));
        Assert.True(TicketWorkflow.CanChangePriority(
            ticket, new TicketActor(Guid.CreateVersion7(), false, true)));
        Assert.False(TicketWorkflow.CanChangePriority(
            ticket, new TicketActor(Guid.CreateVersion7(), true, false)));
        Assert.False(TicketWorkflow.CanChangePriority(ticket, new TicketActor(CustomerId, false, false)));

        ticket.Status = TicketStatus.Closed;
        Assert.False(TicketWorkflow.CanChangePriority(ticket, new TicketActor(AgentId, true, false)));
    }

    private static Ticket NewTicket() => Ticket.Create(
        "Printer is broken",
        "The office printer refuses to print anything.",
        Guid.CreateVersion7(),
        CustomerId,
        Created,
        Normal);
}
