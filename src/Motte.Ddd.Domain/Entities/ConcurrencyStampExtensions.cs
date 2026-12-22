namespace Motte.Domain.Entities;

/// <summary>Helpers for assigning or preserving concurrency stamps.</summary>
public static class ConcurrencyStampExtensions
{
    /// <summary>Assigns the stamp when a non-empty value is supplied.</summary>
    /// <param name="entity">Entity carrying the stamp.</param>
    /// <param name="concurrencyStamp">New stamp, or null/empty to retain the current value.</param>
    public static void SetConcurrencyStampIfNotNull(this IHasConcurrencyStamp entity, string? concurrencyStamp)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (!string.IsNullOrEmpty(concurrencyStamp))
        {
            entity.ConcurrencyStamp = concurrencyStamp;
        }
    }
}
