namespace Motte.Domain.Entities.Events;

/// <summary>No-op implementation of <see cref="IEntityChangeEventHelper"/>.</summary>
public sealed class NullEntityChangeEventHelper : IEntityChangeEventHelper
{
    /// <summary>Gets the shared no-op instance.</summary>
    public static NullEntityChangeEventHelper Instance { get; } = new();

    NullEntityChangeEventHelper()
    {
    }

    /// <inheritdoc />
    public ValueTask PublishEntityCreatedEventAsync(object entity, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask PublishEntityUpdatedEventAsync(object entity, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask PublishEntityDeletedEventAsync(object entity, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }
}
