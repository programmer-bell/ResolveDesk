using Xunit;

// Every test class talks to the same PostgreSQL database. Running them in parallel makes
// aggregate assertions (dashboard totals) flaky because other classes insert tickets
// between a snapshot and the assertion. Serializing costs a few seconds but is deterministic.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
