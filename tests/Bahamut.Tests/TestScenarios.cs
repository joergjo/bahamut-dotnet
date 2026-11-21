using Bahamut.Contracts;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>Scripts the tests share.</summary>
internal static class TestScenarios
{
    /// <summary>When act 6 starts in the main scenario: the presenter switches Fleet Dispatch back on (increment 37).</summary>
    public static readonly long Act6 = SimClock.Parse("T+30:30");

    /// <summary>
    /// The main scenario compiled without the clock, up to act 6: acts 1 to 5 and nothing after them, the script tests of the
    /// earlier increments were written against. Without the clock no evidence ages out, so act 6 needs <see cref="ScenarioCompiler.Schedule"/>.
    /// </summary>
    public static List<ScheduledItem> MainUpToAct6() =>
        [.. ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).Where(i => i.SimTimeMs < Act6)];

    /// <summary>
    /// The main scenario with its clock (decision 0013), as the golden log plays it, but nobody switches Fleet Dispatch back on:
    /// act 6's pause and switch are left out, so both autonomous trucks keep waiting for a person after act 5.
    /// </summary>
    public static List<ScheduledItem> MainScheduleWithoutAct6() =>
        [.. ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()).Where(i => i.SimTimeMs != Act6 || ClockTicks.IsTick(i))];
}
