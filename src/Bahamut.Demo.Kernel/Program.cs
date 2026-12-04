using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;

// Usage: dotnet run --project src/Bahamut.Demo.Kernel -- [scenario] [--jsonl] [--baseline]
//        dotnet run --project src/Bahamut.Demo.Kernel -- [scenario] --check-cache [--cache=dir] [--model=tag]
//   scenario       built-in scenario name (default: seismic-after-blast)
//   --jsonl        print the JSON Lines event log (the golden-log format) instead of the table
//   --baseline     play the radio baseline instead (no agents, people on the radio with fixed delays)
//   --check-cache  check that the rationale cache holds every text the scenario needs (the agents' rationales and,
//                  since increment 27, the preset answers of the control room's Ask); exit code 0 if
//                  complete, 2 if entries are missing. Cache directory: --cache=, else
//                  BAHAMUT_RATIONALE_CACHE, else rationale-cache. Model tag: --model=, else Llm__Model,
//                  else gemma4:26b (the agent hosts' default).
//        dotnet run --project src/Bahamut.Demo.Kernel -- --nats-config
//   --nats-config  print the NATS server configuration rendered from the bus permissions (increment 29); the repository
//                  keeps it in deploy/nats/nats.conf
//        dotnet run --project src/Bahamut.Demo.Kernel -- --replay [--save=file.jsonl]
//        dotnet run --project src/Bahamut.Demo.Kernel -- --replay=file.jsonl
//   --replay       replay the latest recorded run in the kernel and compare (increment 30b): the kernel is fed the simulator's
//                  events and the people's steps as recorded, and must publish what the live components published (rationale
//                  text aside). Reads JetStream at NATS_URL (default nats://localhost:4222) as the bus user "replay", or the
//                  run from a JSON Lines file (--replay=file); --save= keeps the run read from JetStream as such a file.
//                  Exit code 0 if the kernel reproduces the run, 3 if it does not, 1 if there is nothing to replay.
if (args.Contains("--nats-config"))
{
    Console.Write(BusPermissions.NatsConfig());
    return 0;
}

if (args.Any(a => a == "--replay" || a.StartsWith("--replay=", StringComparison.Ordinal)))
{
    return await ReplayCommand.RunAsync(Option("--replay="), Option("--save="), Console.Out, CancellationToken.None);
}

var name = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? BuiltInScenarios.SeismicAfterBlastName;
if (!BuiltInScenarios.Names.Contains(name))
{
    Console.Error.WriteLine($"Unknown scenario '{name}'. Built-in scenarios: {string.Join(", ", BuiltInScenarios.Names)}.");
    return 1;
}

if (args.Contains("--check-cache"))
{
    var cacheDir = Option("--cache=") ?? Environment.GetEnvironmentVariable("BAHAMUT_RATIONALE_CACHE") ?? "rationale-cache";
    var model = Option("--model=") ?? Environment.GetEnvironmentVariable("Llm__Model") ?? "gemma4:26b";
    var report = await RationaleCacheCheck.RunAsync(BuiltInScenarios.ByName(name), cacheDir, model, CancellationToken.None);

    Console.WriteLine($"Rationale cache for '{name}': model {report.ModelTag}, directory {Path.GetFullPath(report.CacheDirectory)}");
    foreach (var entry in report.Entries)
    {
        Console.WriteLine($"  {(entry.Present ? "ok     " : "MISSING")}  {entry.PromptVersion,-20} {Path.GetFileName(entry.File)}");
    }

    var rationales = report.Entries.Count(e => !e.IsAnswer);
    var answers = report.Entries.Count(e => e.IsAnswer);
    var missingRationales = report.Missing.Count(e => !e.IsAnswer);
    var missingAnswers = report.Missing.Count(e => e.IsAnswer);
    Console.WriteLine(report.Complete
        ? $"Complete: {rationales} of {rationales} rationales and {answers} of {answers} preset answers cached."
        : $"Incomplete: {missingRationales} of {rationales} rationales and {missingAnswers} of {answers} preset answers missing. " +
          (missingRationales > 0
              ? "Play the scenario once with the model (scripts/demo.sh prerun), then check again."
              : "Fill the answers with the model (scripts/demo.sh prerun, or Bahamut.Web --fill-answers), then check again."));
    return report.Complete ? 0 : 2;
}

var scenario = BuiltInScenarios.ByName(name);
var baseline = args.Contains("--baseline");
var kernel = new DemoKernel(baseline ? RadioBaseline.Components() : DemoComponents.Create());
var events = await kernel.RunAsync(baseline ? RadioBaseline.Schedule(scenario) : ScenarioCompiler.Schedule(scenario), CancellationToken.None);

if (args.Contains("--jsonl"))
{
    Console.Out.Write(EventLog.ToJsonLines(events));
    return 0;
}

Console.WriteLine(baseline
    ? $"Scenario '{name}', radio baseline - components: {string.Join(", ", kernel.ComponentNames)} - no agents"
    : $"Scenario '{name}' - components: {string.Join(", ", kernel.ComponentNames)} - rationales: template text");
Console.WriteLine();
Console.Write(EventLog.ToTable(events));
Console.WriteLine();
Console.WriteLine($"{events.Count} events.");

// The success measures (increment 22), demo values: this run and the other one, over the same time.
var end = RadioBaseline.End(scenario);
var agents = KpiMeter.Measure(baseline ? await new DemoKernel(DemoComponents.Create()).RunAsync(ScenarioCompiler.Schedule(scenario), CancellationToken.None) : events, end);
var radio = KpiMeter.Measure(baseline ? events : RadioBaseline.Run(scenario), end);
Console.WriteLine();
Console.WriteLine($"Success measures, {SimClock.Format(events[0].SimTimeMs)} to {SimClock.Format(end)} (demo values):");
Console.WriteLine($"  with agents     {agents.Line()}");
Console.WriteLine($"  radio baseline  {radio.Line()}");
return 0;

string? Option(string prefix) =>
    args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.Ordinal)) is { } arg && arg.Length > prefix.Length
        ? arg[prefix.Length..]
        : null;
