using Motte.Application.Dtos;

namespace Motte.Application.Services;

/// <summary>CRUD service that uses the same DTO type for single reads and list items.</summary>
/// <typeparam name="TEntityDto">Type of the entity DTO.</typeparam>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
/// <typeparam name="TGetListInput">Type of the list query input.</typeparam>
/// <typeparam name="TCreateInput">Type of the create input.</typeparam>
/// <typeparam name="TUpdateInput">Type of the update input.</typeparam>
public interface ICrudAppService<TEntityDto, TKey, in TGetListInput, in TCreateInput, in TUpdateInput>
    : ICrudAppService<TEntityDto, TEntityDto, TKey, TGetListInput, TCreateInput, TUpdateInput>;
