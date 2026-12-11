using ResolveDesk.Domain.Tickets;

namespace ResolveDesk.Domain.Sla;

/// <summary>
/// Response and resolution targets for one priority. One row per priority.
/// </summary>
public sealed class SlaPolicy
{
    public Priority Priority { get; set; }

    public int FirstResponseMinutes { get; set; }

    public int ResolutionMinutes { get; set; }
}
