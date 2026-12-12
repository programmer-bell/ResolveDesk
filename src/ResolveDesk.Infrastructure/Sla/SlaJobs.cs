using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ResolveDesk.Application.Sla;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.Infrastructure.Sla;

/// <summary>
/// Flags overdue SLA clocks. The query is only a prefilter: the small helpers below make
/// the final decision so paused, resolved and closed tickets are never flagged.
/// </summary>
public sealed class SlaJobs(
    IDbContextFactory<ResolveDeskDbContext> contextFactory,
    TimeProvider timeProvider,
    ILogger<SlaJobs> logger) : ISlaJobs
{
    public async Task<int> FlagBreachesAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();

        // An index on resolution_due_at (where resolution_breached_at is null) serves this query.
        var candidates = await context.Tickets
            .Where(ticket =>
                (ticket.ResponseBreachedAt == null
                    && ticket.FirstRespondedAt == null
                    && ticket.FirstResponseDueAt < now)
                || (ticket.ResolutionBreachedAt == null
                    && ticket.ResolutionDueAt < now))
            .ToListAsync(cancellationToken);

        var changed = 0;
        foreach (var ticket in candidates)
        {
            if (NeedsResponseBreach(ticket, now))
            {
                ticket.ResponseBreachedAt = now;
                context.TicketEvents.Add(NewEvent(ticket.Id, TicketEventType.ResponseBreached, now));
                changed++;
            }

            if (NeedsResolutionBreach(ticket, now))
            {
                ticket.ResolutionBreachedAt = now;
                context.TicketEvents.Add(NewEvent(ticket.Id, TicketEventType.ResolutionBreached, now));
                changed++;
            }
        }

        if (changed == 0)
        {
            return 0;
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Flagged {Count} SLA breaches at {Now:O}.", changed, now);
            return changed;
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another instance may have flagged the same ticket. Every flag is set only when
            // it is still null, so the next run simply picks up whatever is left.
            logger.LogDebug("SLA breach flags lost a concurrent update; the next run will retry.");
            return 0;
        }
    }

    private static bool NeedsResponseBreach(Ticket ticket, DateTimeOffset now) =>
        ticket.ResponseBreachedAt is null
        && ticket.FirstRespondedAt is null
        && ticket.PausedAt is null
        && ticket.Status is not (TicketStatus.Resolved or TicketStatus.Closed)
        && ticket.FirstResponseDueAt < now;

    private static bool NeedsResolutionBreach(Ticket ticket, DateTimeOffset now) =>
        ticket.ResolutionBreachedAt is null
        && ticket.PausedAt is null
        && ticket.Status is not (TicketStatus.Resolved or TicketStatus.Closed)
        && ticket.ResolutionDueAt < now;

    private static TicketEvent NewEvent(Guid ticketId, TicketEventType type, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            TicketId = ticketId,
            ActorId = null,
            Type = type,
            CreatedAt = now
        };
}
