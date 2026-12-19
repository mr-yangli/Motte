namespace Motte.EventBus;

/// <summary>What happens when a bounded local queue is full.</summary>
public enum MotteLocalQueueFullMode
{
    /// <summary>Reject the publish with <see cref="MotteEventQueueFullException"/>.</summary>
    Reject = 0,

    /// <summary>Wait for capacity. The caller's cancellation token bounds the wait.</summary>
    Wait = 1,
}
