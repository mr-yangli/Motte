using System.Collections.Concurrent;

namespace Motte.EventBus;

/// <summary>In-memory record of local events that exhausted their delivery attempts.</summary>
public sealed class MotteLocalDeadLetterQueue
{
    const int Capacity = 256;
    readonly ConcurrentQueue<MotteDeadLetterEntry> _entries = new();

    /// <summary>Returns the dead-lettered events, oldest first.</summary>
    public IReadOnlyList<MotteDeadLetterEntry> Snapshot() => [.. _entries];

    internal void Record(MotteEventEnvelope envelope, Exception exception, int attempts)
    {
        _entries.Enqueue(new MotteDeadLetterEntry(envelope, exception, attempts));
        while (_entries.Count > Capacity && _entries.TryDequeue(out _))
        {
        }
    }
}
