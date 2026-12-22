using Motte.Application.Dtos;

namespace Motte.Application.Services;

/// <summary>CRUD service with distinct DTO types for single reads and list items.</summary>
/// <typeparam name="TEntityDto">Type returned for a single entity.</typeparam>
/// <typeparam name="TListDto">Type returned for list items.</typeparam>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
/// <typeparam name="TQueryInput">Type of the list query input.</typeparam>
/// <typeparam name="TCreateInput">Type of the create input.</typeparam>
/// <typeparam name="TUpdateInput">Type of the update input.</typeparam>
public interface ICrudAppService<TEntityDto, TListDto, TKey, in TQueryInput, in TCreateInput, in TUpdateInput>
    : IReadOnlyAppService<TEntityDto, TListDto, TKey, TQueryInput>,
        ICreateUpdateAppService<TEntityDto, TKey, TCreateInput, TUpdateInput>,
        IDeleteAppService<TKey>;
