namespace Motte.ObjectMapping;

/// <summary>Updates an existing destination instance in place from a source instance using explicit code.</summary>
/// <typeparam name="TSource">The source type.</typeparam>
/// <typeparam name="TDestination">The existing destination type.</typeparam>
public interface IMotteObjectUpdater<in TSource, in TDestination>
{
    /// <summary>Copies the writable fields from <paramref name="source"/> onto <paramref name="destination"/>.</summary>
    /// <param name="source">The source instance.</param>
    /// <param name="destination">The tracked destination instance to update.</param>
    void Map(TSource source, TDestination destination);
}
