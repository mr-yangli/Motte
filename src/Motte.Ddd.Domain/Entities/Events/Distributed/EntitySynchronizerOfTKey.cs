using Motte.Data;
using Motte.Domain.Repositories;
using Motte.ObjectMapping;

namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>
/// Applies distributed entity change events to a local entity identified by a single key.
/// </summary>
/// <typeparam name="TEntity">Local entity type kept in sync.</typeparam>
/// <typeparam name="TKey">Primary key type of the local entity and the incoming ETO.</typeparam>
/// <typeparam name="TSourceEntityEto">ETO carried by the incoming distributed events.</typeparam>
public abstract class EntitySynchronizer<TEntity, TKey, TSourceEntityEto>
    : EntitySynchronizer<TEntity, TSourceEntityEto>
    where TEntity : class, IEntity<TKey>
    where TSourceEntityEto : IEntityEto<TKey>
{
    readonly IRepository<TEntity, TKey> _repository;

    /// <summary>Creates a synchronizer over a keyed repository.</summary>
    /// <param name="objectMapper">Mapper that creates a local entity from an ETO.</param>
    /// <param name="objectUpdater">Updater that copies ETO fields onto an existing local entity.</param>
    /// <param name="repository">Repository used to read and write the local entity.</param>
    protected EntitySynchronizer(
        IMotteObjectMapper<TSourceEntityEto, TEntity> objectMapper,
        IMotteObjectUpdater<TSourceEntityEto, TEntity> objectUpdater,
        IRepository<TEntity, TKey> repository)
        : base(
            objectMapper,
            objectUpdater,
            new KeyedRepositoryAdapter<TEntity, TKey>(
                repository ?? throw new ArgumentNullException(nameof(repository))))
    {
        _repository = repository;
    }

    /// <summary>Gets the keyed repository used to look up the local entity.</summary>
    protected new IRepository<TEntity, TKey> Repository => _repository;

    /// <inheritdoc />
    protected override ValueTask<TEntity?> FindLocalEntityAsync(
        TSourceEntityEto eto,
        CancellationToken cancellationToken)
        => Repository.FindAsync(eto.Id, cancellationToken);
}
