namespace Motte.Domain.Entities.Auditing;

/// <summary>Entity base class that stores creator, modifier, and deleter display names.</summary>
public abstract class FullAuditedEntityWithUserNames
    : FullAuditedEntity, Motte.Data.IHasCreatorName, Motte.Data.IHasModifierName, Motte.Data.IHasDeleterName
{
    /// <inheritdoc />
    public virtual string? CreatorName { get; set; }

    /// <inheritdoc />
    public virtual string? ModifierName { get; set; }

    /// <inheritdoc />
    public virtual string? DeleterName { get; set; }
}
