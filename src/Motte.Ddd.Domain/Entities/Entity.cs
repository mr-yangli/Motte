namespace Motte.Domain.Entities;

/// <summary>
/// Base class for entities identified by one key.
/// </summary>
/// <remarks>
/// The key is marked as application assigned for QuickSql: Motte entities receive their identifiers
/// before the insert (normally from <c>IMotteIdGenerator</c>), rather than relying on database
/// identity or sequence generation.
/// </remarks>
public abstract class Entity : Motte.Data.IEntity
{
    /// <summary>Creates an entity and attaches the ambient tenant when it implements <see cref="Motte.Data.ITenantEntity"/>.</summary>
    protected Entity()
    {
        EntityHelper.TrySetTenantId(this);
    }

    /// <summary>Returns the key values that identify this entity.</summary>
    public abstract object?[] GetKeys();

    /// <summary>Compares this entity with another one by type, tenant, and key values.</summary>
    public bool EntityEquals(Motte.Data.IEntity? other) => EntityHelper.EntityEquals(this, other);

    /// <inheritdoc />
    public override string ToString()
        => $"[ENTITY: {GetType().Name}] Keys = {string.Join(", ", GetKeys())}";
}
