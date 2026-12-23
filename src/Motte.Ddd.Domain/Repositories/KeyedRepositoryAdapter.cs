using System.Linq.Expressions;
using Motte.Data;
using QuickSql;
using QuickSql.Query;

namespace Motte.Domain.Repositories;

/// <summary>Adapts a keyed repository to the key-free contract used by services and synchronizers.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <param name="repository">The keyed repository to wrap.</param>
public sealed class KeyedRepositoryAdapter<TEntity, TKey>(IRepository<TEntity, TKey> repository)
    : IRepository<TEntity>
    where TEntity : class, IEntity<TKey>
{
    readonly IRepository<TEntity, TKey> _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TEntity>> GetListAsync(
        Expression<Func<TEntity, bool>>? predicate = null,
        string? sorting = null,
        CancellationToken cancellationToken = default)
        => _repository.GetListAsync(predicate, sorting, cancellationToken);

    /// <inheritdoc />
    public ValueTask<PagedResult<TEntity>> GetPagedListAsync(
        int skipCount,
        int maxResultCount,
        Expression<Func<TEntity, bool>>? predicate = null,
        string? sorting = null,
        CancellationToken cancellationToken = default)
        => _repository.GetPagedListAsync(skipCount, maxResultCount, predicate, sorting, cancellationToken);

    /// <inheritdoc />
    public ValueTask<int> CountAsync(
        Expression<Func<TEntity, bool>>? predicate = null,
        CancellationToken cancellationToken = default)
        => _repository.CountAsync(predicate, cancellationToken);

    /// <inheritdoc />
    public ValueTask<bool> AnyAsync(
        Expression<Func<TEntity, bool>>? predicate = null,
        CancellationToken cancellationToken = default)
        => _repository.AnyAsync(predicate, cancellationToken);

    /// <inheritdoc />
    public IQuery<TEntity> Query() => _repository.Query();

    /// <inheritdoc />
    public ValueTask<TEntity> InsertAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default)
        => _repository.InsertAsync(entity, autoSave, cancellationToken);

    /// <inheritdoc />
    public ValueTask InsertManyAsync(
        IEnumerable<TEntity> entities,
        bool autoSave = false,
        CancellationToken cancellationToken = default)
        => _repository.InsertManyAsync(entities, autoSave, cancellationToken);

    /// <inheritdoc />
    public ValueTask<TEntity> UpdateAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default)
        => _repository.UpdateAsync(entity, autoSave, cancellationToken);

    /// <inheritdoc />
    public ValueTask DeleteAsync(
        TEntity entity,
        bool autoSave = false,
        CancellationToken cancellationToken = default)
        => _repository.DeleteAsync(entity, autoSave, cancellationToken);

    /// <inheritdoc />
    public ValueTask DeleteManyAsync(
        IEnumerable<TEntity> entities,
        bool autoSave = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entities);
        return _repository.DeleteManyAsync(entities.Select(static entity => entity.Id), autoSave, cancellationToken);
    }
}
