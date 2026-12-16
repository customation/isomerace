using Xunit;

namespace Customation.IsomerAce.IntegrationTests;

/// <summary>A test that takes over half a minute: it runs only when ISOMERACE_SLOW_TESTS is 1.</summary>
public sealed class SlowFactAttribute : FactAttribute
{
    public SlowFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("ISOMERACE_SLOW_TESTS") != "1")
        {
            Skip = "Takes over 30 seconds. Set ISOMERACE_SLOW_TESTS=1 to run it.";
        }
    }
}

/// <summary>
/// A test that copies from one server to the other, so it needs both. Where
/// only one is there (each job of the build has one), ISOMERACE_ONE_SERVER is 1.
/// </summary>
public sealed class TwoServersFactAttribute : FactAttribute
{
    public TwoServersFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("ISOMERACE_ONE_SERVER") == "1")
        {
            Skip = "Needs SQL Server and PostgreSQL together; ISOMERACE_ONE_SERVER is 1.";
        }
    }
}
