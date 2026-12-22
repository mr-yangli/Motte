namespace Motte.Domain.Entities;

/// <summary>Implemented by entities that carry an optimistic concurrency stamp.</summary>
public interface IHasConcurrencyStamp
{
    /// <summary>Gets or sets the concurrency stamp compared by updates.</summary>
    string ConcurrencyStamp { get; set; }
}
