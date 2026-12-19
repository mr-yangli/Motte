namespace Motte.EventBus;

/// <summary>Takes delivery of one envelope from a transport and decides between inbox storage and direct dispatch.</summary>
public interface IMotteEventReceiver
{
    /// <summary>Receives one envelope. Completion means the transport may acknowledge the message.</summary>
    ValueTask ReceiveAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default);
}
