namespace Motte.EventBus;

/// <summary>Maps integration event types to the stable name carried in envelopes.</summary>
public static class MotteIntegrationEventName
{
    /// <summary>Current envelope payload schema version.</summary>
    public const int CurrentVersion = 1;

    /// <summary>Returns the stable name of an integration event type.</summary>
    public static string For<TEvent>()
        where TEvent : IMotteIntegrationEvent
        => For(typeof(TEvent));

    /// <summary>Returns the stable name of an integration event type.</summary>
    public static string For(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        return eventType.FullName ?? eventType.Name;
    }
}
