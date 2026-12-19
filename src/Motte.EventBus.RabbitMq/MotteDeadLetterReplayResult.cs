namespace Motte.EventBus.RabbitMq;

/// <summary>Outcome of one dead-letter replay pass.</summary>
/// <param name="Replayed">Messages republished to the exchange and acknowledged from the dead-letter queue.</param>
/// <param name="Failed">Messages that could not be replayed; the first failure stops the pass and is requeued.</param>
public sealed record MotteDeadLetterReplayResult(int Replayed, int Failed);
