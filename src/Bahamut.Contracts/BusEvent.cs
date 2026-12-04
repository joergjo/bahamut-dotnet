using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bahamut.Contracts;

/// <summary>
/// Every message on the bus. The payload stays raw JSON so the bus itself is type-agnostic;
/// consumers read it with <see cref="Read{T}"/>.
/// </summary>
/// <param name="Id">Deterministic id, e.g. "sim-0007" or "safety-risk-0003".</param>
/// <param name="Subject">NATS subject, always below <see cref="Subjects.Prefix"/>.</param>
/// <param name="SimTimeMs">Simulated time in milliseconds relative to T+0. Never wall-clock time.</param>
/// <param name="Source">Component that published the event.</param>
public sealed record BusEvent(string Id, string Subject, long SimTimeMs, string Source, JsonElement Payload)
{
    /// <summary>
    /// The person's action this event follows from (increment 30a): the id of a person's decision, command or dispatch by hand
    /// (<see cref="Causes.IsPersonsAction"/>) whose cascade produced the event, directly or through other components. Stamped
    /// where the kernel and the live hosts hand an event to a component (<see cref="Causes.Stamp"/>), never by a component
    /// itself. Null (and not serialized) for everything else.
    /// </summary>
    [JsonPropertyName("cause")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Cause { get; init; }

    public T Read<T>() =>
        Payload.Deserialize<T>(BahamutJson.Options)
        ?? throw new InvalidOperationException($"Event {Id} carries no {typeof(T).Name} payload.");

    public static BusEvent Create<T>(string id, string subject, long simTimeMs, string source, T payload) =>
        new(id, subject, simTimeMs, source, JsonSerializer.SerializeToElement<object?>(payload, BahamutJson.Options));

    [JsonIgnore]
    public string SimTime => SimClock.Format(SimTimeMs);
}

public static class BahamutJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };
}
