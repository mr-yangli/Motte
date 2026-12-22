namespace Motte.Application.Services;

/// <summary>Combines create and update operations.</summary>
/// <typeparam name="TEntityDto">Type of the entity DTO.</typeparam>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
/// <typeparam name="TCreateInput">Type of the create input.</typeparam>
/// <typeparam name="TUpdateInput">Type of the update input.</typeparam>
public interface ICreateUpdateAppService<TEntityDto, TKey, in TCreateInput, in TUpdateInput>
    : ICreateAppService<TKey, TCreateInput>, IUpdateAppService<TKey, TUpdateInput>;
