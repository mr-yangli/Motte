using System.Text.Json;

namespace Motte.EventBus;

/// <summary>JSON encoding shared by the bus, the outbox/inbox tables, and the RabbitMQ transport.</summary>
public static class MotteEventJson
{
    static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Serializes an event payload using the event's runtime type.</summary>
    public static string SerializePayload(object eventData, Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        ArgumentNullException.ThrowIfNull(eventType);
        return JsonSerializer.Serialize(eventData, eventType, Options);
    }

    /// <summary>Deserializes an event payload into the declared event type.</summary>
    public static object DeserializePayload(string payload, Type eventType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);
        ArgumentNullException.ThrowIfNull(eventType);
        return JsonSerializer.Deserialize(payload, eventType, Options)
            ?? throw new JsonException($"The payload of event '{eventType.FullName}' was null.");
    }

    /// <summary>Serializes a complete envelope for the wire.</summary>
    public static string SerializeEnvelope(MotteEventEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return JsonSerializer.Serialize(envelope, Options);
    }

    /// <summary>Deserializes a complete envelope from the wire.</summary>
    public static MotteEventEnvelope DeserializeEnvelope(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize<MotteEventEnvelope>(json, Options)
            ?? throw new JsonException("The event envelope was null.");
    }
}
