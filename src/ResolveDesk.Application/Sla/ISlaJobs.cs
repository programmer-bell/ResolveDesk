namespace ResolveDesk.Application.Sla;

/// <summary>
/// Repeating SLA maintenance. Each method reads the clock from TimeProvider and is safe
/// to call more than once: any work it does is written once and then skipped.
/// </summary>
public interface ISlaJobs
{
    /// <summary>Flags overdue response and resolution clocks. Returns the number of tickets changed.</summary>
    Task<int> FlagBreachesAsync(CancellationToken cancellationToken);
}
