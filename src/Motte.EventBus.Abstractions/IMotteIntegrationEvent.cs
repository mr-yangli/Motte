namespace Motte.EventBus;

/// <summary>
/// A fact meant to cross a module or process boundary.
/// </summary>
/// <remarks>
/// Unlike <see cref="IMotteDomainEvent"/>, an integration event is delivered outside the originating
/// transaction and may be handled by another process. Delivery is at least once; handlers must be idempotent.
/// </remarks>
public interface IMotteIntegrationEvent;
