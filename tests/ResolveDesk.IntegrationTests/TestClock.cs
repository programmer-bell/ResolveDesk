namespace ResolveDesk.IntegrationTests;

/// <summary>
/// A controllable clock for tests that need deadlines to land at a known instant.
/// TimeProvider is registered in the test host, so services see this instead of system time.
/// </summary>
internal sealed class TestClock : TimeProvider
{
    private DateTimeOffset _utcNow;

    public TestClock(DateTimeOffset utcNow) => _utcNow = utcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan amount) => _utcNow += amount;
}
