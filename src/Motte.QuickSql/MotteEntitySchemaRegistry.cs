using System.Collections.Concurrent;
using System.Data.Common;
using QuickSql.Metadata;
using QuickSql.Schema;

namespace Motte.QuickSql;

/// <summary>
/// Wraps QuickSql's generated schema registry and applies Motte's application-assigned key convention.
/// </summary>
internal sealed class MotteEntitySchemaRegistry(IEntitySchemaRegistry inner) : IEntitySchemaRegistry, IGeneratedEntityTypes
{
    readonly IEntitySchemaRegistry _inner = inner;
    readonly ConcurrentDictionary<Type, EntityContract> _contracts = new();

    /// <inheritdoc />
    public IEntityTypeSchema<T> Schema<T>() where T : class
        => new MotteEntityTypeSchema<T>(_inner.Schema<T>(), Contract<T>());

    /// <inheritdoc />
    public IEntityValidator<T> Validator<T>() where T : class => _inner.Validator<T>();

    /// <inheritdoc />
    public EntityContract Contract<T>() where T : class => Contract(typeof(T));

    /// <inheritdoc />
    public EntityContract Contract(Type clrType)
    {
        ArgumentNullException.ThrowIfNull(clrType);
        return _contracts.GetOrAdd(
            clrType,
            static (type, registry) => MotteEntityKeyConvention.Adjust(registry._inner.Contract(type)),
            this);
    }

    /// <inheritdoc />
    public Func<DbDataReader, ReadPlan, object> ReadDelegate(Type clrType) => _inner.ReadDelegate(clrType);

    /// <inheritdoc />
    public IBoxedEntityAccessor Accessors(Type clrType) => _inner.Accessors(clrType);

    /// <inheritdoc />
    public IReadOnlyCollection<Type> RegisteredTypes => _inner.RegisteredTypes;

    /// <inheritdoc />
    public IReadOnlyCollection<Type> GeneratedTypes
        => _inner is IGeneratedEntityTypes generated ? generated.GeneratedTypes : [];
}
