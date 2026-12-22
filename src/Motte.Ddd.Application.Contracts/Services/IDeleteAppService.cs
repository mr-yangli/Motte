namespace Motte.Application.Services;

/// <summary>Deletes one entity by key.</summary>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
public interface IDeleteAppService<TKey> : IApplicationService
{
    /// <summary>Deletes an entity identified by its key.</summary>
    /// <param name="id">The entity key.</param>
    Task DeleteAsync(TKey id);
}
