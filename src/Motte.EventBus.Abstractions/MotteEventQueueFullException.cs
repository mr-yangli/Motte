namespace Motte.EventBus;

/// <summary>Raised when a bounded local queue refuses a publish because it is full.</summary>
public sealed class MotteEventQueueFullException : InvalidOperationException
{
    /// <summary>Creates the exception with the queue's capacity.</summary>
    public MotteEventQueueFullException(int capacity)
        : base($"The local integration event queue is full (capacity {capacity}).")
    {
        Capacity = capacity;
    }

    /// <summary>Capacity of the queue that refused the publish.</summary>
    public int Capacity { get; }
}
