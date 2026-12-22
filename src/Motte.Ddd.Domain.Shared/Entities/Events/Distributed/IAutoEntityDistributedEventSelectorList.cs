namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>A list of named type selectors for automatic distributed entity events.</summary>
public interface IAutoEntityDistributedEventSelectorList : IList<NamedTypeSelector>;
