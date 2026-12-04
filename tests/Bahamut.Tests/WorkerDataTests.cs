using System.Reflection;
using System.Text.Json;
using Bahamut.Bus.Nats;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Presentation;

namespace Bahamut.Tests;

/// <summary>
/// Increment 31, POPIA: worker data has its own stream with a short retention, and only the safety officer sees a worker's
/// hours on screen (decision 0021, <c>docs/governance.md</c>).
/// </summary>
public class WorkerDataTests
{
    private static readonly string[] Scenarios = ["seismic-after-blast", "methane-section-2"];

    private static List<BusEvent> Golden(string scenario) =>
    [
        .. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", $"{scenario}.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!),
    ];

    // ---- Retention ------------------------------------------------------------------------------------

    /// <summary>Every subject <see cref="Subjects"/> names, with a heartbeat and a kill switch for the prefixes.</summary>
    private static IEnumerable<string> NamedSubjects() =>
        typeof(Subjects).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true, FieldType: var t } && t == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Where(s => s.StartsWith(Subjects.Prefix + ".", StringComparison.Ordinal) && !s.EndsWith('.') && !s.Contains('>', StringComparison.Ordinal))
            .Append(Subjects.Heartbeat(Heartbeat.SafetyLayer))
            .Append(Subjects.KillSwitch(BusPermissions.FleetDispatch));

    [Fact]
    public void Every_subject_is_kept_by_exactly_one_stream()
    {
        var subjects = NamedSubjects().Concat(Scenarios.SelectMany(s => Golden(s).Select(e => e.Subject))).Distinct().ToList();
        Assert.Contains(Subjects.SimCaption, subjects);
        Assert.All(subjects, subject => Assert.Single(AuditStreams.All, s => s.Captures(subject)));
    }

    [Fact]
    public void Worker_data_has_its_own_stream_with_the_shorter_retention()
    {
        Assert.Equal(AuditStreams.WorkerData, AuditStreams.For(Subjects.CrewPosition));
        Assert.Equal(AuditStreams.WorkerData, AuditStreams.For(Subjects.ShiftRosterProposed));

        // A person's decision and command name the person, and stay: they are the accountability record (decision 0020).
        string[] accountability = [Subjects.HumanDecision, Subjects.HumanCommand, Subjects.FleetCommandApproved, Subjects.RiskRecommendation, Subjects.SensorProximity];
        Assert.All(accountability, subject => Assert.Equal(AuditStreams.Operations, AuditStreams.For(subject)));

        Assert.Equal(TimeSpan.FromDays(30), AuditStreams.WorkerData.MaxAge);
        Assert.True(AuditStreams.WorkerData.MaxAge < AuditStreams.Operations.MaxAge);
        Assert.Equal([NatsEventBus.StreamName, NatsEventBus.WorkerDataStreamName], AuditStreams.All.Select(s => s.Name));
    }

    [Fact]
    public void Every_host_may_set_up_both_streams_and_nobody_may_delete_or_purge_one()
    {
        foreach (var stream in AuditStreams.All)
        {
            Assert.Contains($"$JS.API.STREAM.CREATE.{stream.Name}", BusPermissions.StreamSetup);
            Assert.Contains($"$JS.API.STREAM.UPDATE.{stream.Name}", BusPermissions.StreamSetup);
        }

        Assert.DoesNotContain(BusPermissions.StreamSetup, s => s.Contains("DELETE", StringComparison.Ordinal) || s.Contains("PURGE", StringComparison.Ordinal) || s.Contains('>', StringComparison.Ordinal) || s.Contains('*', StringComparison.Ordinal));
    }

    [Fact]
    public void The_stream_config_carries_the_retention()
    {
        var config = NatsEventBus.Config(AuditStreams.WorkerData);
        Assert.Equal((NatsEventBus.WorkerDataStreamName, TimeSpan.FromDays(30)), (config.Name, config.MaxAge));
        Assert.Equal(["bahamut.crew.>", "bahamut.shift.>"], config.Subjects);
    }

    // ---- Hours on screen ------------------------------------------------------------------------------

    [Theory]
    [InlineData("crew-a-fitter (fitter) would work 10 h 35 min by T+08:00:00, more than 10 h per shift", "crew-a-fitter (fitter) would work more than 10 h per shift by T+08:00:00")]
    [InlineData("Fitter would work 10 h 35 min (limit 10 h)", "Fitter would work over 10 h")]
    [InlineData("flag: fitter would work 11 h", "flag: fitter would work over 10 h")]
    [InlineData("Shift Planning flags crew-a-fitter (fitter) would work 10 h 35 min by T+08:00:00, more than 10 h per shift", "Shift Planning flags crew-a-fitter (fitter) would work more than 10 h per shift by T+08:00:00")]
    [InlineData("No fitter on shift for failing fan-2a", "No fitter on shift for failing fan-2a")]
    public void A_flag_without_the_hours_names_the_limit(string text, string expected) =>
        Assert.Equal(expected, WorkerData.WithoutHours(text));

    [Fact]
    public void Only_the_safety_officer_sees_the_hours()
    {
        Assert.Equal("10 h 35 min", WorkerData.Hours("10 h 35 min", SignedIn.SafetyOfficer));
        Assert.Equal("over 10 h", WorkerData.Hours("10 h 35 min", SignedIn.Controller));
        Assert.Equal("over 10 h", WorkerData.Hours("10 h 35 min", SignedIn.Presenter));
        Assert.Equal("over 10 h", WorkerData.Hours("10 h 35 min", null));

        var chip = new PersonChip("crew-a-fitter", "crew-a's fitter", "10 h 35 min", "Fitter would work 10 h 35 min (limit 10 h)");
        Assert.Equal(("crew-a's fitter ⚠ 10 h 35 min", "Fitter would work 10 h 35 min (limit 10 h)"), (chip.TextFor(SignedIn.SafetyOfficer), chip.TitleFor(SignedIn.SafetyOfficer)));
        Assert.Equal(("crew-a's fitter ⚠ over 10 h", "Fitter would work over 10 h"), (chip.TextFor(SignedIn.Controller), chip.TitleFor(SignedIn.Controller)));
        Assert.Equal(chip.Text, chip.TextFor(SignedIn.SafetyOfficer));
    }

    /// <summary>
    /// Everything the screen shows that can carry a worker's hours, as <paramref name="viewer"/> sees it, after every event of a
    /// golden log: the log's lines, the activity lines, the inbox's flags and person chips, the map's callouts and figures.
    /// The same calls as the Razor components (<c>Log</c>, <c>InboxItemCard</c>, <c>PersonChipView</c>, <c>MineMapView</c>).
    /// </summary>
    private static HashSet<string> Screen(IEnumerable<BusEvent> log, StaffMember viewer)
    {
        var (feed, inbox, map) = (new Feed(), new Inbox(), new MineMap());
        var texts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var evt in log)
        {
            feed.Add(evt);
            inbox.Add(evt);
            map.Add(evt);
            var items = inbox.Snapshot.Open.Concat(inbox.Snapshot.Decided);
            foreach (var item in items)
            {
                texts.UnionWith(item.Flags.Concat(item.ConflictFlags).Append(item.Flag ?? "").Select(t => WorkerData.For(t, viewer)));
                if (item.Person is { } chip)
                {
                    texts.UnionWith([chip.TextFor(viewer), chip.TitleFor(viewer)]);
                }
            }

            texts.UnionWith(map.Snapshot.Callouts.SelectMany(c => c.Lines).Select(l => WorkerData.For(l, viewer)));
            texts.UnionWith(map.Snapshot.People.Where(p => p.Flag is not null).Select(p => WorkerData.Hours(p.Flag!, viewer)));
        }

        texts.UnionWith(feed.Snapshot.Entries.SelectMany(e => new[] { WorkerData.For(e.Text, viewer), e.Plain }));
        return texts;
    }

    [Theory]
    [InlineData("seismic-after-blast")]
    [InlineData("methane-section-2")]
    public void No_one_but_the_safety_officer_sees_a_workers_hours_in_either_show(string scenario)
    {
        var log = Golden(scenario);
        var hours = log.Where(e => e.Subject == Subjects.ShiftRosterProposed)
            .SelectMany(e => e.Read<ShiftRosterProposal>().Members.Where(m => m.FatigueViolation))
            .Select(m => SimClock.Hours(m.ProjectedHours))
            .Distinct()
            .ToList();

        foreach (var viewer in new[] { SignedIn.Controller, SignedIn.Presenter })
        {
            var screen = Screen(log, viewer);
            Assert.All(hours, h => Assert.DoesNotContain(screen, t => t.Contains(h, StringComparison.Ordinal)));
            Assert.DoesNotContain(screen, t => System.Text.RegularExpressions.Regex.IsMatch(t, @"would work \d"));
        }

        // The main show's fitter: the safety officer sees the number on the chip, the figure, the card and in the log; the
        // others see that the fitter is over the limit.
        if (scenario == "seismic-after-blast")
        {
            Assert.Equal(["10 h 35 min"], hours);
            Assert.Contains(Screen(log, SignedIn.SafetyOfficer), t => t.Contains("10 h 35 min", StringComparison.Ordinal));
            Assert.Contains("crew-a's fitter ⚠ over 10 h", Screen(log, SignedIn.Controller));
        }
    }
}
