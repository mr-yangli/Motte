using System.Collections.Concurrent;

namespace Motte.EventBus;

/// <summary>Resolves a stable event name back to its CLR type across the loaded application assemblies.</summary>
internal static class MotteIntegrationEventTypeResolver
{
    static readonly ConcurrentDictionary<string, Type?> Cache = new(StringComparer.Ordinal);

    static MotteIntegrationEventTypeResolver()
    {
        // A miss for a type whose assembly is not loaded yet must not stay negative for the process lifetime.
        AppDomain.CurrentDomain.AssemblyLoad += static (_, _) => Cache.Clear();
    }

    public static Type? Resolve(string eventName, MotteIntegrationEventHandlerRegistry? registry = null)
    {
        if (registry?.FindEventType(eventName) is { } declared)
        {
            return declared;
        }

        return Cache.GetOrAdd(eventName, static name =>
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type? type;
                try
                {
                    type = assembly.GetType(name, throwOnError: false);
                }
                catch (Exception exception) when (exception is FileNotFoundException or FileLoadException or BadImageFormatException)
                {
                    continue;
                }

                if (type is not null && typeof(IMotteIntegrationEvent).IsAssignableFrom(type))
                {
                    return type;
                }
            }

            return null;
        });
    }
}
