namespace Motte.Domain.Entities;

/// <summary>Produces process-wide monotonic ordering numbers for aggregate events.</summary>
public static class EventOrderGenerator
{
    static long _lastOrder;

    /// <summary>Returns the next event order.</summary>
    public static long GetNext() => Interlocked.Increment(ref _lastOrder);
}
