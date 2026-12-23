using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Motte.EventBus;

/// <summary>
/// Index of the registered integration event handlers by event type, built once from the service collection.
/// </summary>
/// <remarks>
/// The index mirrors <see cref="MotteDomainEventHandlerRegistry"/>: a handler declares its event type through
/// its generic interface, so a scope constructs only the handlers for the events it receives. A handler type
/// registered through both the non-generic and the closed generic contract is still one handler.
/// </remarks>
public sealed class MotteIntegrationEventHandlerRegistry
{
    readonly Lazy<Index> _index;

    /// <summary>Indexes the handlers of a service collection when first used.</summary>
    public MotteIntegrationEventHandlerRegistry(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _index = new Lazy<Index>(() => Index.Build(services));
    }

    /// <summary>Whether any integration event handler is registered.</summary>
    public bool IsEmpty => _index.Value.IsEmpty;

    /// <summary>The registrations that may handle an event type, in registration order.</summary>
    public IReadOnlyList<Candidate> For(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        return _index.Value.For(eventType);
    }

    /// <summary>Finds the event type declared by a registered handler for the given stable event name.</summary>
    public Type? FindEventType(string eventName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        return _index.Value.FindEventType(eventName);
    }

    /// <summary>One integration event handler registration.</summary>
    /// <param name="Order">Registration position; handlers run in this order.</param>
    /// <param name="EventType">Declared event type, or null when only the created instance can say.</param>
    /// <param name="Activate">Creates the handler in the scope of the given provider.</param>
    public readonly record struct Candidate(int Order, Type? EventType, ObjectFactory Activate);

    static IEnumerable<Type> Ancestry(Type eventType)
    {
        for (var current = eventType; current is not null; current = current.BaseType)
        {
            yield return current;
        }

        foreach (var contract in eventType.GetInterfaces())
        {
            yield return contract;
        }
    }

    sealed class Index
    {
        readonly Dictionary<Type, List<Candidate>> _typed = [];
        readonly Dictionary<string, Type> _byName = new(StringComparer.Ordinal);
        readonly List<Candidate> _opaque = [];

        public bool IsEmpty => _typed.Count == 0 && _opaque.Count == 0;

        public Type? FindEventType(string eventName)
            => _byName.TryGetValue(eventName, out var type) ? type : null;

        public IReadOnlyList<Candidate> For(Type eventType)
        {
            if (IsEmpty)
            {
                return [];
            }

            List<Candidate>? matched = null;
            foreach (var declared in Ancestry(eventType))
            {
                if (_typed.TryGetValue(declared, out var entries))
                {
                    (matched ??= []).AddRange(entries);
                }
            }

            if (matched is null)
            {
                return _opaque.Count == 0 ? [] : [.. _opaque];
            }

            matched.AddRange(_opaque);
            matched.Sort(static (left, right) => left.Order.CompareTo(right.Order));
            return matched;
        }

        public static Index Build(IServiceCollection services)
        {
            var index = new Index();
            var order = 0;

            // A handler can implement several closed contracts (an entity synchronizer handles created,
            // updated, and deleted at once). Dedup by implementation and event type, not by type alone,
            // or the second contract would be dropped; the non-generic contract still collapses into the
            // typed one when both were registered.
            var typedImplementations = new HashSet<Type>();
            foreach (var descriptor in services)
            {
                if (descriptor.ServiceKey is null
                    && IsHandlerContract(descriptor.ServiceType)
                    && descriptor.ServiceType.IsGenericType
                    && descriptor.ImplementationType is { } implementation)
                {
                    typedImplementations.Add(implementation);
                }
            }

            var seenTyped = new HashSet<(Type Implementation, Type EventType)>();
            foreach (var descriptor in services)
            {
                // Keyed registrations are not part of the unkeyed handler collection the bus dispatches to.
                if (descriptor.ServiceKey is not null || !IsHandlerContract(descriptor.ServiceType))
                {
                    continue;
                }

                if (descriptor.ServiceType.IsGenericType)
                {
                    var eventType = descriptor.ServiceType.GetGenericArguments()[0];
                    if (descriptor.ImplementationType is { } implementation
                        && !seenTyped.Add((implementation, eventType)))
                    {
                        continue;
                    }

                    index.AddTyped(order++, descriptor, eventType);
                    continue;
                }

                if (descriptor.ImplementationType is { } opaqueImplementation)
                {
                    if (typedImplementations.Contains(opaqueImplementation))
                    {
                        continue;
                    }

                    if (DeclaredEventType(opaqueImplementation) is { } eventType)
                    {
                        if (!seenTyped.Add((opaqueImplementation, eventType)))
                        {
                            continue;
                        }

                        index.AddTyped(order++, descriptor, eventType);
                        continue;
                    }
                }

                index.AddOpaque(order++, descriptor);
            }

            return index;
        }

        static bool IsHandlerContract(Type serviceType)
            => serviceType == typeof(IMotteIntegrationEventHandler)
                || (serviceType.IsGenericType
                    && serviceType.GetGenericTypeDefinition() == typeof(IMotteIntegrationEventHandler<>));

        void AddTyped(int order, ServiceDescriptor descriptor, Type eventType)
        {
            if (!_typed.TryGetValue(eventType, out var entries))
            {
                _typed[eventType] = entries = [];
            }

            entries.Add(new Candidate(order, eventType, ActivationOf(descriptor)));
            _byName[MotteIntegrationEventName.For(eventType)] = eventType;
        }

        void AddOpaque(int order, ServiceDescriptor descriptor)
            => _opaque.Add(new Candidate(order, null, ActivationOf(descriptor)));

        static ObjectFactory ActivationOf(ServiceDescriptor descriptor)
            => descriptor.ImplementationInstance is { } instance
                ? (_, _) => instance
                : descriptor.ImplementationFactory is { } factory
                    ? (provider, _) => factory(provider)
                    : descriptor.ImplementationType is { } type
                        ? (provider, _) => provider.GetService(type)
                            ?? ActivatorUtilities.CreateInstance(provider, type)
                        : static (_, _) => throw new InvalidOperationException(
                            "A registration for 'IMotteIntegrationEventHandler' declares no type, factory, or instance.");

        static Type? DeclaredEventType(Type implementation)
        {
            if (!typeof(IMotteIntegrationEventHandler).IsAssignableFrom(implementation))
            {
                return null;
            }

            Type? declared = null;
            foreach (var contract in implementation.GetInterfaces())
            {
                if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IMotteIntegrationEventHandler<>))
                {
                    if (declared is not null)
                    {
                        return null;
                    }

                    declared = contract.GetGenericArguments()[0];
                }
            }

            return declared is not null && ReportsTheInterfaceDefault(implementation) ? declared : null;
        }

        static bool ReportsTheInterfaceDefault(Type implementation)
        {
            var getter = typeof(IMotteIntegrationEventHandler)
                .GetProperty(nameof(IMotteIntegrationEventHandler.EventType))!.GetMethod!;
            var map = implementation.GetInterfaceMap(typeof(IMotteIntegrationEventHandler));
            for (var i = 0; i < map.InterfaceMethods.Length; i++)
            {
                if (map.InterfaceMethods[i] == getter)
                {
                    return map.TargetMethods[i].DeclaringType is { IsGenericType: true } target
                        && target.GetGenericTypeDefinition() == typeof(IMotteIntegrationEventHandler<>);
                }
            }

            return false;
        }
    }
}
