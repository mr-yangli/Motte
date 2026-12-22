namespace Motte.Application.Services;

/// <summary>Updates one entity from an input.</summary>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
/// <typeparam name="TUpdateInput">Type of the update input.</typeparam>
public interface IUpdateAppService<TKey, in TUpdateInput> : IApplicationService
{
    /// <summary>Updates an entity identified by its key.</summary>
    /// <param name="id">The entity key.</param>
    /// <param name="input">The update input.</param>
    Task UpdateAsync(TKey id, TUpdateInput input);
}
