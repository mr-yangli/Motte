namespace Motte.Application.Services;

/// <summary>Creates one entity from an input.</summary>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
/// <typeparam name="TCreateInput">Type of the create input.</typeparam>
public interface ICreateAppService<TKey, in TCreateInput> : IApplicationService
{
    /// <summary>Creates an entity and returns its key.</summary>
    /// <param name="input">The create input.</param>
    Task<TKey> CreateAsync(TCreateInput input);
}
