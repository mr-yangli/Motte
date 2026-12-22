namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>Default mutable selector list for automatic distributed entity events.</summary>
public sealed class AutoEntityDistributedEventSelectorList
    : List<NamedTypeSelector>, IAutoEntityDistributedEventSelectorList;
