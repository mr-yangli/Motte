using Motte.Data;
using Motte.EventBus;

namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>Distributed event published when an entity is updated.</summary>
/// <typeparam name="TEntityEto">Type of the entity event transfer object.</typeparam>
[Serializable]
public class EntityUpdatedEto<TEntityEto> : IMotteIntegrationEvent
{
    /// <summary>Creates an event without an entity for deserialization.</summary>
    public EntityUpdatedEto()
    {
    }

    /// <summary>Creates an event for the given entity transfer object.</summary>
    /// <param name="entity">The entity transfer object.</param>
    public EntityUpdatedEto(TEntityEto entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        Entity = entity;
    }

    /// <summary>Gets or sets the entity transfer object.</summary>
    public TEntityEto Entity { get; set; } = default!;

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
