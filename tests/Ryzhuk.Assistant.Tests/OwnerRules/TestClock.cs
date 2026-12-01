namespace Ryzhuk.Assistant.Tests.OwnerRules;

/// <summary>Manually advanced clock shared by the TASK-047a service tests.</summary>
internal sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
