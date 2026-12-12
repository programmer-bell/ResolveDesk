using Microsoft.EntityFrameworkCore;
using ResolveDesk.Application.Dashboard;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.Infrastructure.Dashboard;

/// <summary>
/// PostgreSQL is the source of truth for dashboard counts. Every number comes from one
/// short query against tickets; the read is deliberately free of permission logic.
/// </summary>
public sealed class DashboardQueries(
    IDbContextFactory<ResolveDeskDbContext> contextFactory,
    TimeProvider timeProvider) : IDashboardQueries
{
    private static readonly TicketStatus[] OpenStatuses =
    [
        TicketStatus.New,
        TicketStatus.Assigned,
        TicketStatus.InProgress,
        TicketStatus.WaitingOnCustomer
    ];

    public async Task<DashboardSummary> GetSummaryAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var open = await context.Tickets
            .CountAsync(ticket => OpenStatuses.Contains(ticket.Status), cancellationToken);

        var breached = await context.Tickets.CountAsync(
            ticket => ticket.Status != TicketStatus.Closed
                && (ticket.ResponseBreachedAt != null || ticket.ResolutionBreachedAt != null),
            cancellationToken);

        // New tickets have no assignee by database constraint; the extra check documents intent.
        var unassigned = await context.Tickets.CountAsync(
            ticket => ticket.Status == TicketStatus.New && ticket.AssigneeId == null,
            cancellationToken);

        // Two simple queries translate cleanly to SQL; a group join with filtered counts
        // inside its projection does not. Active agents with no tickets still get a row
        // with zeroes; inactive agents are excluded below.
        var agents = await (
                from user in context.Users
                join userRole in context.UserRoles on user.Id equals userRole.UserId
                join role in context.Roles on userRole.RoleId equals role.Id
                where role.NormalizedName == RoleNames.Agent.ToUpperInvariant() && user.IsActive
                select new { user.Id, user.DisplayName })
            .ToListAsync(cancellationToken);

        var counts = await context.Tickets
            .Where(ticket => ticket.AssigneeId != null)
            .GroupBy(ticket => ticket.AssigneeId)
            .Select(group => new
            {
                AgentId = group.Key!.Value,
                Open = group.Count(ticket => OpenStatuses.Contains(ticket.Status)),
                Breached = group.Count(ticket => ticket.Status != TicketStatus.Closed
                    && (ticket.ResponseBreachedAt != null || ticket.ResolutionBreachedAt != null))
            })
            .ToDictionaryAsync(count => count.AgentId, cancellationToken);

        var perAgent = agents
            .Select(agent => counts.TryGetValue(agent.Id, out var count)
                ? new AgentQueueSummary(agent.Id, agent.DisplayName, count.Open, count.Breached)
                : new AgentQueueSummary(agent.Id, agent.DisplayName, 0, 0))
            .OrderBy(agent => agent.DisplayName)
            .ToArray();

        return new DashboardSummary(open, breached, unassigned, perAgent, timeProvider.GetUtcNow());
    }
}
