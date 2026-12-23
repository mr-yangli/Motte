using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Motte.Data;
using Motte.ObjectMapping;

namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>
/// Maps an entity instance to its configured ETO, or to the fallback <see cref="EntityEto"/>.
/// </summary>
/// <remarks>
/// A mapping registered in <see cref="MotteDistributedEntityEventOptions.EtoMappings"/> resolves the
/// explicit <see cref="IMotteObjectMapper{TSource,TDestination}"/> from the current scope; a missing mapper
/// is a configuration error rather than a silent fallback, because the host asked for that ETO type.
/// Entities without a mapping entry use <see cref="EntityEto"/> carrying the CLR type name and keys.
/// </remarks>
public sealed class EntityToEtoMapper(
    IOptions<MotteDistributedEntityEventOptions> options,
    IServiceProvider services) : IEntityToEtoMapper
{
    static readonly ConcurrentDictionary<(Type Entity, Type Eto), MethodInfo> MapMethods = new();

    /// <inheritdoc />
    public object? Map(object entityObj)
    {
        ArgumentNullException.ThrowIfNull(entityObj);
        if (entityObj is not IEntity entity)
        {
            return null;
        }

        var entityType = entityObj.GetType();
        if (!options.Value.EtoMappings.TryGetValue(entityType, out var mapping))
        {
            var keys = EntityHelper.GetKeys(entityObj);
            var keyText = string.Join(
                ",",
                keys.Select(static key => Convert.ToString(key, CultureInfo.InvariantCulture) ?? string.Empty));
            return new EntityEto(entityType.FullName ?? entityType.Name, keyText);
        }

        var mapperContract = typeof(IMotteObjectMapper<,>).MakeGenericType(entityType, mapping.EtoType);
        var mapper = services.GetService(mapperContract)
            ?? throw new InvalidOperationException(
                $"No {mapperContract.FullName} is registered for the ETO mapping of '{entityType.FullName}'. "
                + "Register an explicit mapper with AddMotteObjectMapper<TEntity, TEntityEto, TMapper>() or remove "
                + "the EtoMappings entry.");

        var mapMethod = MapMethods.GetOrAdd(
            (entityType, mapping.EtoType),
            static key => typeof(IMotteObjectMapper<,>)
                .MakeGenericType(key.Entity, key.Eto)
                .GetMethod(nameof(IMotteObjectMapper<object, object>.Map))!);

        try
        {
            return mapMethod.Invoke(mapper, [entityObj]);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }
}
