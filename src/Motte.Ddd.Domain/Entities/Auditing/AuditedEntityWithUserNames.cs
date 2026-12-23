namespace Motte.Domain.Entities.Auditing;

/// <summary>Entity base class that stores creator and last-modifier display names.</summary>
public abstract class AuditedEntityWithUserNames
    : AuditedEntity, Motte.Data.IHasCreatorName, Motte.Data.IHasModifierName
{
    /// <inheritdoc />
    public virtual string? CreatorName { get; set; }

    /// <inheritdoc />
    public virtual string? ModifierName { get; set; }
}
