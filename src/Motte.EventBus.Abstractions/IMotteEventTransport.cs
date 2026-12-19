namespace Motte.EventBus;

/// <summary>Carries integration event envelopes to the configured provider.</summary>
public interface IMotteEventTransport
{
    /// <summary>Sends one envelope.</summary>
    ValueTask PublishAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default);

    /// <summary>Sends several envelopes in order, as one batch where the provider supports it.</summary>
    ValueTask PublishManyAsync(IReadOnlyList<MotteEventEnvelope> envelopes, CancellationToken cancellationToken = default);
}
