using System.Linq.Expressions;
using Motte.Data;
using Motte.Domain.Repositories;
using QuickSql;
using QuickSql.Query;

namespace Motte.Application.Services;

/// <summary>Adapts a keyed read-only repository to the key-free contract used by read-only base services.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <param name="repository">The keyed read-only repository to wrap.</param>
internal sealed class KeyedReadOnlyRepositoryAdapter<TEntity, TKey>(IReadOnlyRepository<TEntity, TKey> repository)
    : IReadOnlyRepository<TEntity>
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
}
