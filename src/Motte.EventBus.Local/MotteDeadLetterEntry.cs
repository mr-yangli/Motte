namespace Motte.EventBus;

/// <summary>One local delivery that exhausted its attempts.</summary>
/// <param name="Envelope">The event that could not be delivered.</param>
/// <param name="Exception">The failure from the last attempt.</param>
/// <param name="Attempts">How many attempts were made.</param>
public sealed record MotteDeadLetterEntry(MotteEventEnvelope Envelope, Exception Exception, int Attempts);
