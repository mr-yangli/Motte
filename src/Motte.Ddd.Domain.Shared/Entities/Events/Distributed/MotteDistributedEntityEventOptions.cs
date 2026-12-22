namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>Options controlling automatic distribution of entity change events.</summary>
public sealed class MotteDistributedEntityEventOptions
{
    /// <summary>Creates default options with empty selector and mapping collections.</summary>
    public MotteDistributedEntityEventOptions()
    {
        AutoEventSelectors = new AutoEntityDistributedEventSelectorList();
        IgnoredEventSelectors = new AutoEntityDistributedEventSelectorList();
        EtoMappings = new EtoMappingDictionary();
    }

    /// <summary>Gets the selectors deciding which entity types publish distributed events automatically.</summary>
    public IAutoEntityDistributedEventSelectorList AutoEventSelectors { get; }

    /// <summary>Gets the selectors excluding entity types from automatic distributed events.</summary>
    public IAutoEntityDistributedEventSelectorList IgnoredEventSelectors { get; }

    /// <summary>Gets or sets the entity-to-ETO mapping dictionary.</summary>
    public EtoMappingDictionary EtoMappings { get; set; }
}
