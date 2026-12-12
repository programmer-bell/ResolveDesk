namespace ResolveDesk.Application.Dashboard;

/// <summary>
/// Read-only dashboard counts shared by the API and the Blazor page.
/// </summary>
public interface IDashboardQueries
{
    Task<DashboardSummary> GetSummaryAsync(CancellationToken cancellationToken);
}

/// <summary>
/// A snapshot of live workload. "Open" means still being worked on (not Resolved or Closed).
/// "Breached" includes Resolved tickets that breached before resolution, but not Closed ones.
/// </summary>
public sealed record DashboardSummary(
    int Open,
    int Breached,
    int Unassigned,
    AgentQueueSummary[] PerAgent,
    DateTimeOffset GeneratedAt);

public sealed record AgentQueueSummary(Guid AgentId, string DisplayName, int Open, int Breached);
