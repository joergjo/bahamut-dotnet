using Bahamut.Demo.Kernel;
using Bahamut.Scenario;

// Usage: dotnet run --project src/Bahamut.Demo.Kernel -- [scenario] [--jsonl]
//   scenario  built-in scenario name (default: seismic-after-blast)
//   --jsonl   print the JSON Lines event log (the golden-log format) instead of the table
var name = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? BuiltInScenarios.SeismicAfterBlastName;
if (!BuiltInScenarios.Names.Contains(name))
{
    Console.Error.WriteLine($"Unknown scenario '{name}'. Built-in scenarios: {string.Join(", ", BuiltInScenarios.Names)}.");
    return 1;
}

var kernel = new DemoKernel(DemoComponents.Create());
var events = await kernel.RunAsync(ScenarioCompiler.Compile(BuiltInScenarios.ByName(name)), CancellationToken.None);

if (args.Contains("--jsonl"))
{
    Console.Out.Write(EventLog.ToJsonLines(events));
    return 0;
}

Console.WriteLine($"Scenario '{name}' - components: {string.Join(", ", kernel.ComponentNames)} - rationales: template text");
Console.WriteLine();
Console.Write(EventLog.ToTable(events));
Console.WriteLine();
Console.WriteLine($"{events.Count} events.");
return 0;
