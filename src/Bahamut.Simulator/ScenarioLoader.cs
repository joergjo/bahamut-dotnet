using Bahamut.Scenario;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Bahamut.Simulator;

public static class ScenarioLoader
{
    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    public static ScenarioDefinition Parse(string yaml) => Yaml.Deserialize<ScenarioDefinition>(yaml);

    public static ScenarioDefinition Load(string path) => Parse(File.ReadAllText(path));
}
