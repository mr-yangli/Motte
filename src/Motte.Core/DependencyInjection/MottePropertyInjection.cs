using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Motte.DependencyInjection;

/// <summary>
/// Rewrites service registrations whose implementations declare <see cref="MotteInjectAttribute"/> properties
/// so the marked properties are resolved from the container after construction.
/// </summary>
internal static class MottePropertyInjection
{
    static readonly ConcurrentDictionary<Type, PropertyInfo[]> Cache = new();

    [ThreadStatic]
    static HashSet<Type>? _resolving;

    public static void Apply(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        for (var index = 0; index < services.Count; index++)
        {
            var descriptor = services[index];
            if (descriptor.IsKeyedService)
            {
                continue;
            }

            if (descriptor.ImplementationType is { } implementationType)
            {
                if (implementationType.IsGenericTypeDefinition || implementationType.ContainsGenericParameters)
                {
                    continue;
                }

                var properties = InjectableProperties(implementationType);
                if (properties.Length == 0)
                {
                    continue;
                }

                services[index] = new ServiceDescriptor(
                    descriptor.ServiceType,
                    provider => Activate(provider, implementationType, properties),
                    descriptor.Lifetime);
            }
        }
    }

    static PropertyInfo[] InjectableProperties(Type implementationType) =>
        Cache.GetOrAdd(implementationType, static type =>
        {
            var properties = new List<PropertyInfo>();
            for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
            {
                foreach (var property in current.GetProperties(
                             BindingFlags.Instance
                             | BindingFlags.Public
                             | BindingFlags.NonPublic
                             | BindingFlags.DeclaredOnly))
                {
                    if (property.GetCustomAttribute<MotteInjectAttribute>(inherit: false) is null
                        || property.SetMethod is null
                        || property.GetIndexParameters().Length != 0)
                    {
                        continue;
                    }

                    properties.Add(property);
                }
            }

            properties.Reverse();
            return [.. properties];
        });

    static object Activate(
        IServiceProvider provider,
        Type implementationType,
        PropertyInfo[] properties)
    {
        var resolving = _resolving ??= [];
        if (!resolving.Add(implementationType))
        {
            throw new InvalidOperationException(
                $"Property injection for '{implementationType.FullName}' formed a dependency cycle.");
        }

        try
        {
            return Inject(provider, ActivatorUtilities.CreateInstance(provider, implementationType), properties, implementationType);
        }
        finally
        {
            resolving.Remove(implementationType);
        }
    }

    static object Inject(
        IServiceProvider provider,
        object instance,
        PropertyInfo[] properties,
        Type implementationType)
    {
        foreach (var property in properties)
        {
            var value = provider.GetService(property.PropertyType);
            if (value is null)
            {
                throw new InvalidOperationException(
                    $"Cannot inject property '{implementationType.FullName}.{property.Name}': "
                    + $"service '{property.PropertyType.FullName}' is not registered.");
            }

            property.SetValue(instance, value);
        }

        return instance;
    }
}
