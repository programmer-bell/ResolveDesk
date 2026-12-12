namespace ResolveDesk.Domain.Sla;

/// <summary>
/// Calendar-time SLA deadlines (docs/FEATURES.md section 5). Both clocks run from
/// creation time and are pushed forward by every second the resolution clock was paused.
/// Keeping the formula here means creation, priority changes and resuming all agree.
/// </summary>
public static class SlaDeadlines
{
    public static DateTimeOffset FirstResponse(
        DateTimeOffset createdAt,
        int firstResponseMinutes,
        long pausedSeconds) =>
        createdAt.AddMinutes(firstResponseMinutes).AddSeconds(pausedSeconds);

    public static DateTimeOffset Resolution(
        DateTimeOffset createdAt,
        int resolutionMinutes,
        long pausedSeconds) =>
        createdAt.AddMinutes(resolutionMinutes).AddSeconds(pausedSeconds);
}
