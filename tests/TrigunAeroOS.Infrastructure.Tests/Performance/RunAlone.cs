namespace TrigunAeroOS.Infrastructure.Tests.Performance;

/// <summary>
/// Tests that measure time or process-wide memory run alone, never beside other test classes:
/// xUnit runs classes in parallel, and a neighbour seeding 400,000 records would otherwise show
/// up in the soak test's memory figure or slow a timed query.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RunAlone
{
    public const string Name = "Measurements (run alone)";
}
