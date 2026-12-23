using Microsoft.Extensions.DependencyInjection;
using Motte.Domain.Entities.Events;

namespace Motte.QuickSql;

/// <summary>Hands the changed tracked entities to the registered entity change event helper after a save.</summary>
internal static class MotteEntityChangeTrigger
{
    /// <summary>Publishes entity change events for a successful save.</summary>
    /// <param name="changes">Entities changed by the save.</param>
    /// <param name="services">Scope services used to resolve the helper.</param>
    /// <param name="cancellationToken">Cancels publishing.</param>
    public static async ValueTask TriggerAsync(
        MotteTrackedEntityChanges changes,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (changes.IsEmpty)
        {
            return;
        }

        var helper = services.GetService<IEntityChangeEventHelper>();
        if (helper is null)
        {
            return;
        }

        if (changes.Added is { } added)
        {
            foreach (var entity in added)
            {
                await helper.PublishEntityCreatedEventAsync(entity, cancellationToken);
            }
        }

        if (changes.Modified is { } modified)
        {
            foreach (var entity in modified)
            {
                await helper.PublishEntityUpdatedEventAsync(entity, cancellationToken);
            }
        }

        if (changes.Deleted is { } deleted)
        {
            foreach (var entity in deleted)
            {
                await helper.PublishEntityDeletedEventAsync(entity, cancellationToken);
            }
        }
    }
}
