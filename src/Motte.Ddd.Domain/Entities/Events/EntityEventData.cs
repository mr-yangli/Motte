using Motte.Data;
using Motte.EventBus;

namespace Motte.Domain.Entities.Events;

/// <summary>Base event data describing a change to one entity.</summary>
/// <typeparam name="TEntity">Type of the entity that changed.</typeparam>
/// <param name="entity">The entity that changed.</param>
[Serializable]
public class EntityEventData<TEntity>(TEntity entity) : IMotteDomainEvent
{
    /// <summary>Gets the entity that changed.</summary>
    public TEntity Entity { get; } = entity ?? throw new ArgumentNullException(nameof(entity));

    /// <summary>Returns whether the entity owns a tenant identifier.</summary>
    /// <param name="tenantId">Receives the tenant identifier when the entity is tenant scoped.</param>
    public virtual bool IsMultiTenant(out long? tenantId)
    {
        if (Entity is ITenantEntity tenantEntity)
        {
            tenantId = tenantEntity.TenantId;
            return true;
        }

        tenantId = null;
        return false;
    }
}
