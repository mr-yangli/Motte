using System.Reflection;
using Motte.Data;
using Motte.MultiTenancy;

namespace Motte.Domain.Entities;

/// <summary>Helpers for entity identity, keys, and multi-tenant checks.</summary>
public static class EntityHelper
{
    /// <summary>Gets the key values of an entity, or an empty array when no key can be determined.</summary>
    /// <param name="entity">The entity instance.</param>
    /// <exception cref="ArgumentException">The instance does not implement <see cref="IEntity"/>.</exception>
    public static object?[] GetKeys(object entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity is not IEntity)
        {
            throw new ArgumentException("Given object is not an entity.", nameof(entity));
        }

        return KeysOf(entity) ?? [];
    }

    /// <summary>Returns whether the entity type carries a tenant identifier.</summary>
    public static bool IsMultiTenant<TEntity>()
        where TEntity : Motte.Data.IEntity
        => IsMultiTenant(typeof(TEntity));

    /// <summary>Returns whether the type implements <see cref="ITenantEntity"/>.</summary>
    public static bool IsMultiTenant(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return typeof(ITenantEntity).IsAssignableFrom(type);
    }

    /// <summary>Compares two entities by type, tenant, and key values.</summary>
    public static bool EntityEquals(object? entity1, object? entity2)
    {
        if (entity1 is null || entity2 is null)
        {
            return false;
        }

        if (ReferenceEquals(entity1, entity2))
        {
            return true;
        }

        if (entity1 is not Motte.Data.IEntity || entity2 is not Motte.Data.IEntity)
        {
            return false;
        }

        var type1 = entity1.GetType();
        var type2 = entity2.GetType();
        if (!type1.IsAssignableFrom(type2) && !type2.IsAssignableFrom(type1))
        {
            return false;
        }

        if (entity1 is ITenantEntity tenant1 && entity2 is ITenantEntity tenant2
            && tenant1.TenantId != tenant2.TenantId)
        {
            return false;
        }

        if (HasDefaultKeys(entity1) && HasDefaultKeys(entity2))
        {
            return false;
        }

        var keys1 = KeysOf(entity1);
        var keys2 = KeysOf(entity2);
        if (keys1 is null || keys2 is null || keys1.Length != keys2.Length)
        {
            return false;
        }

        for (var index = 0; index < keys1.Length; index++)
        {
            var key1 = keys1[index];
            var key2 = keys2[index];
            if (key1 is null)
            {
                if (key2 is not null)
                {
                    return false;
                }

                continue;
            }

            if (key2 is null || IsDefaultKeyValue(key1) && IsDefaultKeyValue(key2) || !key1.Equals(key2))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns whether the type represents a Motte entity.</summary>
    public static bool IsEntity(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return typeof(Motte.Data.IEntity).IsAssignableFrom(type);
    }

    /// <summary>Throws when the type is not a Motte entity.</summary>
    public static void CheckEntity(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!IsEntity(type))
        {
            throw new ArgumentException(
                $"Given type is not an entity: {type.AssemblyQualifiedName}. It must implement {typeof(Motte.Data.IEntity).AssemblyQualifiedName}.",
                nameof(type));
        }
    }

    /// <summary>Returns whether the type declares a single-key entity contract.</summary>
    public static bool IsEntityWithId(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return FindPrimaryKeyType(type) is not null;
    }

    /// <summary>Returns whether the entity's key still equals the type default, including zero/negative numeric keys.</summary>
    public static bool HasDefaultId<TKey>(Motte.Data.IEntity<TKey> entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (EqualityComparer<TKey>.Default.Equals(entity.Id, default!))
        {
            return true;
        }

        if (typeof(TKey) == typeof(int))
        {
            return Convert.ToInt32(entity.Id) <= 0;
        }

        if (typeof(TKey) == typeof(long))
        {
            return Convert.ToInt64(entity.Id) <= 0;
        }

        return false;
    }

    /// <summary>Returns whether every key value is unset.</summary>
    public static bool HasDefaultKeys(object entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity is not Motte.Data.IEntity)
        {
            throw new ArgumentException("Given object is not an entity.", nameof(entity));
        }

        var keys = KeysOf(entity);
        if (keys is null || keys.Length == 0)
        {
            return true;
        }

        foreach (var key in keys)
        {
            if (!IsDefaultKeyValue(key))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Finds the primary key type of an entity implementing <see cref="Motte.Data.IEntity{TKey}"/>.</summary>
    public static Type? FindPrimaryKeyType<TEntity>()
        where TEntity : Motte.Data.IEntity
        => FindPrimaryKeyType(typeof(TEntity));

    /// <summary>Finds the primary key type, or null when the entity has no single key contract.</summary>
    public static Type? FindPrimaryKeyType(Type entityType)
    {
        ArgumentNullException.ThrowIfNull(entityType);
        CheckEntity(entityType);
        foreach (var contract in entityType.GetInterfaces())
        {
            if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(Motte.Data.IEntity<>))
            {
                return contract.GenericTypeArguments[0];
            }
        }

        return null;
    }

    /// <summary>
    /// Copies the ambient tenant identifier onto a newly created tenant entity when it is still unset.
    /// </summary>
    /// <param name="entity">The entity to update when it implements <see cref="ITenantEntity"/>.</param>
    public static void TrySetTenantId(IEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity is not ITenantEntity { TenantId: null } tenantEntity)
        {
            return;
        }

        var tenantId = CurrentTenantAccessor.CurrentId;
        if (tenantId is not null)
        {
            tenantEntity.TenantId = tenantId;
        }
    }

    /// <summary>
    /// Assigns the key when the interface allows it, optionally skipping keys marked with
    /// <see cref="DisableIdGenerationAttribute"/>.
    /// </summary>
    public static void TrySetId<TKey>(
        Motte.Data.IEntity<TKey> entity,
        Func<TKey> idFactory,
        bool checkForDisableIdGenerationAttribute = false)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(idFactory);
        if (checkForDisableIdGenerationAttribute)
        {
            var property = entity.GetType().GetProperty("Id", BindingFlags.Instance | BindingFlags.Public);
            if (property?.GetCustomAttribute<DisableIdGenerationAttribute>(inherit: true) is not null)
            {
                return;
            }
        }

        entity.Id = idFactory();
    }

    static object?[]? KeysOf(object entity)
    {
        if (entity is Entity baseEntity)
        {
            return baseEntity.GetKeys();
        }

        if (entity is Motte.Data.IEntity<long> longEntity)
        {
            return [longEntity.Id];
        }

        if (entity is Motte.Data.IEntity<int> intEntity)
        {
            return [intEntity.Id];
        }

        if (entity is Motte.Data.IEntity<Guid> guidEntity)
        {
            return [guidEntity.Id];
        }

        if (entity is Motte.Data.IEntity<string> stringEntity)
        {
            return [stringEntity.Id];
        }

        var property = entity.GetType().GetProperty("Id", BindingFlags.Instance | BindingFlags.Public);
        var value = property?.GetValue(entity);
        return value is null ? null : [value];
    }

    static bool IsDefaultKeyValue(object? value)
    {
        if (value is null)
        {
            return true;
        }

        if (value is int intValue)
        {
            return intValue <= 0;
        }

        if (value is long longValue)
        {
            return longValue <= 0;
        }

        var type = value.GetType();
        return type.IsValueType && value.Equals(Activator.CreateInstance(type));
    }
}
