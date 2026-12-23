namespace Motte.Domain.Entities.Auditing;

/// <summary>Aggregate root base class that stores creator, modifier, and deleter display names.</summary>
public abstract class FullAuditedAggregateRootWithUserNames
    : FullAuditedAggregateRoot, Motte.Data.IHasCreatorName, Motte.Data.IHasModifierName, Motte.Data.IHasDeleterName
{
    /// <inheritdoc />
    public virtual string? CreatorName { get; set; }

    /// <inheritdoc />
    public virtual string? ModifierName { get; set; }

    /// <inheritdoc />
    public virtual string? DeleterName { get; set; }
}
