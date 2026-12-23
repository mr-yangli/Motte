using Motte.Data;

namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>Convenience extensions for configuring automatic distributed entity event selectors.</summary>
public static class AutoEntityDistributedEventSelectorListExtensions
{
    /// <summary>Selector name that matches every entity type.</summary>
    public const string AllEntitiesSelectorName = "All";

    /// <summary>Adds a selector matching every type in the given namespace and its sub-namespaces.</summary>
    /// <param name="selectors">Selector list to update.</param>
    /// <param name="namespaceName">Namespace prefix to match.</param>
    public static void AddNamespace(this IAutoEntityDistributedEventSelectorList selectors, string namespaceName)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        ArgumentException.ThrowIfNullOrWhiteSpace(namespaceName);

        var selectorName = "Namespace:" + namespaceName;
        if (selectors.Any(selector => string.Equals(selector.Name, selectorName, StringComparison.Ordinal)))
        {
            return;
        }

        selectors.Add(new NamedTypeSelector(
            selectorName,
            type => string.Equals(type.Namespace, namespaceName, StringComparison.Ordinal)
                || (type.Namespace?.StartsWith(namespaceName + ".", StringComparison.Ordinal) ?? false)));
    }

    /// <summary>Adds a selector matching an entity type and every type derived from it.</summary>
    /// <typeparam name="TEntity">Entity type to select.</typeparam>
    /// <param name="selectors">Selector list to update.</param>
    public static void Add<TEntity>(this IAutoEntityDistributedEventSelectorList selectors)
        where TEntity : IEntity
    {
        ArgumentNullException.ThrowIfNull(selectors);

        var selectorName = "Entity:" + typeof(TEntity).FullName;
        if (selectors.Any(selector => string.Equals(selector.Name, selectorName, StringComparison.Ordinal)))
        {
            return;
        }

        selectors.Add(new NamedTypeSelector(
            selectorName,
            type => typeof(TEntity).IsAssignableFrom(type)));
    }

    /// <summary>Removes the selector added for an entity type.</summary>
    /// <typeparam name="TEntity">Entity type whose selector is removed.</typeparam>
    /// <param name="selectors">Selector list to update.</param>
    public static void Remove<TEntity>(this IAutoEntityDistributedEventSelectorList selectors)
        where TEntity : IEntity
    {
        ArgumentNullException.ThrowIfNull(selectors);

        var selectorName = "Entity:" + typeof(TEntity).FullName;
        for (var index = selectors.Count - 1; index >= 0; index--)
        {
            if (string.Equals(selectors[index].Name, selectorName, StringComparison.Ordinal))
            {
                selectors.RemoveAt(index);
            }
        }
    }

    /// <summary>Adds a selector matching every entity type.</summary>
    /// <param name="selectors">Selector list to update.</param>
    public static void AddAll(this IAutoEntityDistributedEventSelectorList selectors)
    {
        ArgumentNullException.ThrowIfNull(selectors);

        if (selectors.Any(selector => string.Equals(selector.Name, AllEntitiesSelectorName, StringComparison.Ordinal)))
        {
            return;
        }

        selectors.Add(new NamedTypeSelector(
            AllEntitiesSelectorName,
            type => typeof(IEntity).IsAssignableFrom(type)));
    }

    /// <summary>Adds a named selector.</summary>
    /// <param name="selectors">Selector list to update.</param>
    /// <param name="selectorName">Unique selector name.</param>
    /// <param name="predicate">Predicate deciding whether a type is selected.</param>
    public static void Add(
        this IAutoEntityDistributedEventSelectorList selectors,
        string selectorName,
        Func<Type, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        ArgumentException.ThrowIfNullOrWhiteSpace(selectorName);
        ArgumentNullException.ThrowIfNull(predicate);

        if (selectors.Any(selector => string.Equals(selector.Name, selectorName, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"There is already a selector with the name '{selectorName}'.");
        }

        selectors.Add(new NamedTypeSelector(selectorName, predicate));
    }

    /// <summary>Adds an unnamed selector.</summary>
    /// <param name="selectors">Selector list to update.</param>
    /// <param name="predicate">Predicate deciding whether a type is selected.</param>
    public static void Add(this IAutoEntityDistributedEventSelectorList selectors, Func<Type, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        selectors.Add(Guid.NewGuid().ToString("N"), predicate);
    }

    /// <summary>Removes a selector by name.</summary>
    /// <param name="selectors">Selector list to update.</param>
    /// <param name="name">Selector name to remove.</param>
    /// <returns><see langword="true"/> when a selector was removed.</returns>
    public static bool RemoveByName(this IAutoEntityDistributedEventSelectorList selectors, string name)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var removed = false;
        for (var index = selectors.Count - 1; index >= 0; index--)
        {
            if (string.Equals(selectors[index].Name, name, StringComparison.Ordinal))
            {
                selectors.RemoveAt(index);
                removed = true;
            }
        }

        return removed;
    }

    /// <summary>Returns whether any selector matches the given entity type.</summary>
    /// <param name="selectors">Selector list to test.</param>
    /// <param name="entityType">Entity type to match.</param>
    public static bool IsMatch(this IAutoEntityDistributedEventSelectorList selectors, Type entityType)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        ArgumentNullException.ThrowIfNull(entityType);
        return selectors.Any(selector => selector.Predicate(entityType));
    }
}
