using System.Text;

namespace Motte.EventBus;

/// <summary>Maps integration event types to the stable name carried in envelopes.</summary>
public static class MotteIntegrationEventName
{
    /// <summary>Current envelope payload schema version.</summary>
    public const int CurrentVersion = 1;

    /// <summary>Returns the stable name of an integration event type.</summary>
    public static string For<TEvent>()
        where TEvent : IMotteIntegrationEvent
        => For(typeof(TEvent));

    /// <summary>Returns the stable name of an integration event type.</summary>
    public static string For(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        return StableName(eventType);
    }

    static string StableName(Type type)
    {
        if (type.IsArray)
        {
            var rank = type.GetArrayRank();
            return StableName(type.GetElementType()!) + (rank == 1 ? "[]" : "[" + new string(',', rank - 1) + "]");
        }

        if (!type.IsGenericType)
        {
            return type.FullName ?? type.Name;
        }

        // Type.FullName embeds assembly-qualified generic arguments (including Version and PublicKeyToken),
        // so the same closed generic event would get a different name after an assembly version bump.
        var definition = type.GetGenericTypeDefinition();
        var name = definition.FullName ?? definition.Name;
        var arguments = type.GetGenericArguments();
        var builder = new StringBuilder(name);
        builder.Append('[');
        for (var index = 0; index < arguments.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            builder.Append(StableName(arguments[index]));
        }

        builder.Append(']');
        return builder.ToString();
    }
}
