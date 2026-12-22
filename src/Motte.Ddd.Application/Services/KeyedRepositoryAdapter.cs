using System.Linq.Expressions;
using Motte.Data;
using Motte.QuickSql;
using QuickSql;
using QuickSql.Query;

namespace Motte.Application.Services;

/// <summary>Adapts a keyed repository to the key-free contract used by CRUD base services.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <param name="repository">The keyed repository to wrap.</param>
internal sealed class KeyedRepositoryAdapter<TEntity, TKey>(IRepository<TEntity, TKey> repository)
    : IRepository<TEntity>
    where TEntity : class, IEntity<TKey>
{
    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TEntity>> GetListAsync(
        Expression<Func<TEntity, bool>>? predicate = null,
        string? sorting = null,
        CancellationToken cancellationToken = default)
        => repository.GetListAsync(predicate, sorting, cancellationToken);

    /// <inheritdoc />
    public ValueTask<PagedResult<TEntity>> GetPagedListAsync(
        int skipCount,
        int maxResultCount,
        Expression<Func<TEntity, bool>>? predicate = null,
        string? sorting = null,
        CancellationToken cancellationToken = default)
        => repository.GetPagedListAsync(skipCount, maxResultCount, predicate, sorting, cancellationToken);

    /// <inheritdoc />
    public ValueTask<int> CountAsync(
        Expression<Func<TEntity, bool>>? predicate = null,
        CancellationToken cancellationToken = default)
        => repository.CountAsync(predicate, cancellationToken);

    /// <inheritdoc />
    public ValueTask<bool> AnyAsync(
        Expression<Func<TEntity, bool>>? predicate = null,
        CancellationToken cancellationToken = default)
        => repository.AnyAsync(predicate, cancellationToken);

    /// <inheritdoc />
    public IQuery<TEntity> Query() => repository.Query();

    /// <inheritdoc />
    public ValueTask<TEntity> InsertAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default)
        => repository.InsertAsync(entity, autoSave, cancellationToken);

    /// <inheritdoc />
    public ValueTask InsertManyAsync(
        IEnumerable<TEntity> entities,
        bool autoSave = false,
        CancellationToken cancellationToken = default)
        => repository.InsertManyAsync(entities, autoSave, cancellationToken);

    /// <inheritdoc />
    public ValueTask<TEntity> UpdateAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default)
        => repository.UpdateAsync(entity, autoSave, cancellationToken);

    /// <inheritdoc />
    public ValueTask DeleteAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default)
        => repository.DeleteAsync(entity, autoSave, cancellationToken);

    /// <inheritdoc />
    public ValueTask DeleteManyAsync(
        IEnumerable<TEntity> entities,
        bool autoSave = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entities);
        return repository.DeleteManyAsync(entities.Select(static entity => entity.Id), autoSave, cancellationToken);
    }
}
