using ResolveDesk.Domain.Sla;

namespace ResolveDesk.Domain.Tickets;

/// <summary>
/// A support request. Customers create tickets; agents and admins work on them.
/// </summary>
public sealed class Ticket
{
    public Guid Id { get; set; }

    /// <summary>
    /// Human-readable number (RD-1001, RD-1002 ...). The database assigns it.
    /// </summary>
    public long Number { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public Guid CategoryId { get; set; }

    public Guid CustomerId { get; set; }

    public Guid? AssigneeId { get; set; }

    public Priority Priority { get; set; }

    public TicketStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset FirstResponseDueAt { get; set; }

    public DateTimeOffset ResolutionDueAt { get; set; }

    public DateTimeOffset? FirstRespondedAt { get; set; }

    public DateTimeOffset? PausedAt { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public long PausedSeconds { get; set; }

    public DateTimeOffset? ResponseBreachedAt { get; set; }

    public DateTimeOffset? ResolutionBreachedAt { get; set; }

    /// <summary>PostgreSQL's xmin system column, used for optimistic concurrency.</summary>
    public uint RowVersion { get; set; }

    /// <summary>
    /// Creates a new, unassigned ticket. Customers do not choose a priority, so it starts Normal.
    /// </summary>
    public static Ticket Create(
        string title,
        string description,
        Guid categoryId,
        Guid customerId,
        DateTimeOffset now,
        SlaPolicy normalPolicy)
    {
        var errors = TicketRules.Validate(title, description);
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", errors), nameof(title));
        }

        if (categoryId == Guid.Empty)
        {
            throw new ArgumentException("A category is required.", nameof(categoryId));
        }

        if (customerId == Guid.Empty)
        {
            throw new ArgumentException("A customer is required.", nameof(customerId));
        }

        return new Ticket
        {
            Id = Guid.CreateVersion7(),
            Title = title.Trim(),
            Description = description.Trim(),
            CategoryId = categoryId,
            CustomerId = customerId,
            Priority = Priority.Normal,
            Status = TicketStatus.New,
            CreatedAt = now,
            UpdatedAt = now,
            FirstResponseDueAt = SlaDeadlines.FirstResponse(now, normalPolicy.FirstResponseMinutes, 0),
            ResolutionDueAt = SlaDeadlines.Resolution(now, normalPolicy.ResolutionMinutes, 0),
            PausedSeconds = 0
        };
    }

    /// <summary>Starts the pause clock. Calling it twice does not extend the pause.</summary>
    public void Pause(DateTimeOffset now) => PausedAt ??= now;

    /// <summary>
    /// Ends the pause. The time spent waiting is added to the accumulated paused time and
    /// both deadlines move forward by the same amount, so no SLA time is lost or gained.
    /// </summary>
    public void Resume(DateTimeOffset now)
    {
        var elapsed = ClosePause(now);
        FirstResponseDueAt += elapsed;
        ResolutionDueAt += elapsed;
    }

    /// <summary>
    /// Changes urgency and recalculates both deadlines from creation time with the new
    /// policy. A pause that is still running is counted up to <paramref name="now"/> but
    /// keeps running afterwards (its start moves to now so it is not counted twice).
    /// </summary>
    public void ChangePriority(Priority priority, SlaPolicy policy, DateTimeOffset now)
    {
        if (PausedAt is { } pausedAt)
        {
            PausedSeconds += WholeSeconds(pausedAt, now);
            PausedAt = now;
        }

        Priority = priority;
        RecalculateDeadlines(policy);
    }

    /// <summary>Recomputes deadlines after the SLA policy or accumulated pause changes.</summary>
    public void RecalculateDeadlines(SlaPolicy policy)
    {
        FirstResponseDueAt = SlaDeadlines.FirstResponse(CreatedAt, policy.FirstResponseMinutes, PausedSeconds);
        ResolutionDueAt = SlaDeadlines.Resolution(CreatedAt, policy.ResolutionMinutes, PausedSeconds);
    }

    private TimeSpan ClosePause(DateTimeOffset now)
    {
        if (PausedAt is not { } pausedAt)
        {
            return TimeSpan.Zero;
        }

        var elapsed = TimeSpan.FromSeconds(WholeSeconds(pausedAt, now));
        PausedSeconds += (long)elapsed.TotalSeconds;
        PausedAt = null;
        return elapsed;
    }

    private static long WholeSeconds(DateTimeOffset from, DateTimeOffset to) =>
        Math.Max(0L, (long)(to - from).TotalSeconds);
}
