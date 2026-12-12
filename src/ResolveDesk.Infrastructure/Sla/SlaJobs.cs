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
    private const int BatchSize = 500;

    public async Task<int> FlagBreachesAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();

        // Push the final-decision filters into SQL and bound the batch. Without this,
        // resolved/closed historical tickets would be reconsidered on every tick forever.
        var candidates = await context.Tickets
            .Where(ticket => ticket.PausedAt == null
                && ticket.Status != TicketStatus.Resolved
                && ticket.Status != TicketStatus.Closed
                && ((ticket.ResponseBreachedAt == null
                        && ticket.FirstRespondedAt == null
                        && ticket.FirstResponseDueAt < now)
                    || (ticket.ResolutionBreachedAt == null
                        && ticket.ResolutionDueAt < now)))
            .OrderBy(ticket => ticket.FirstResponseDueAt)
            .ThenBy(ticket => ticket.ResolutionDueAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var changed = 0;
        foreach (var ticket in candidates)
        {
            var flagged = false;
            if (NeedsResponseBreach(ticket, now))
            {
                ticket.ResponseBreachedAt = now;
                context.TicketEvents.Add(NewEvent(ticket.Id, TicketEventType.ResponseBreached, now));
                changed++;
                flagged = true;
            }

            if (NeedsResolutionBreach(ticket, now))
            {
                ticket.ResolutionBreachedAt = now;
                context.TicketEvents.Add(NewEvent(ticket.Id, TicketEventType.ResolutionBreached, now));
                changed++;
                flagged = true;
            }

            if (flagged)
            {
                ticket.UpdatedAt = now;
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

    public async Task<int> AutoCloseResolvedAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var cutoff = now - TicketWorkflow.ReopenWindow;

        var tickets = await context.Tickets
            .Where(ticket => ticket.Status == TicketStatus.Resolved && ticket.ResolvedAt <= cutoff)
            .OrderBy(ticket => ticket.ResolvedAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var changed = 0;
        foreach (var ticket in tickets)
        {
            // The domain rule stays the single source of truth for who may close and when.
            if (!TicketWorkflow.IsAllowed(ticket, TicketTransition.Close, TicketActor.System, now))
            {
                continue;
            }

            ticket.Status = TicketStatus.Closed;
            ticket.ClosedAt = now;
            ticket.UpdatedAt = now;
            ticket.Pause(now);
            context.TicketEvents.Add(NewEvent(
                ticket.Id,
                TicketEventType.StatusChanged,
                now,
                nameof(TicketStatus.Resolved),
                nameof(TicketStatus.Closed)));
            changed++;
        }

        if (changed == 0)
        {
            return 0;
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Auto-closed {Count} resolved tickets at {Now:O}.", changed, now);
            return changed;
        }
        catch (DbUpdateConcurrencyException)
        {
            // A customer may have just changed the same ticket. Leave it for the next run.
            logger.LogDebug("Auto-close lost a concurrent update; the next run will retry.");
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

    private static TicketEvent NewEvent(
        Guid ticketId,
        TicketEventType type,
        DateTimeOffset now,
        string? oldValue = null,
        string? newValue = null) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            TicketId = ticketId,
            ActorId = null,
            Type = type,
            OldValue = oldValue,
            NewValue = newValue,
            CreatedAt = now
        };
}
