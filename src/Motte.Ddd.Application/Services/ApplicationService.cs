using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Motte.Authorization;
using Motte.DependencyInjection;
using Motte.Id;
using Motte.MultiTenancy;
using Motte.ObjectMapping;
using Motte.Security;
using Motte.Uow;

namespace Motte.Application.Services;

/// <summary>
/// Base class for application services with access to the current execution context, mapping, authorization,
/// and unit of work services.
/// </summary>
public abstract class ApplicationService :
    IApplicationService
{
    /// <summary>Gets or sets the lazy service provider injected by the container after construction.</summary>
    [MotteInject]
    public IMotteLazyServiceProvider LazyServiceProvider { get; set; } = default!;

    /// <summary>Gets the ambient tenant context.</summary>
    protected ICurrentTenant CurrentTenant =>
        LazyServiceProvider.LazyGetRequiredService<ICurrentTenant>();

    /// <summary>Gets the ambient current user.</summary>
    protected ICurrentUser CurrentUser =>
        LazyServiceProvider.LazyGetRequiredService<ICurrentUser>();

    /// <summary>Gets the unit of work manager.</summary>
    protected IMotteUnitOfWorkManager UnitOfWorkManager =>
        LazyServiceProvider.LazyGetRequiredService<IMotteUnitOfWorkManager>();

    /// <summary>Gets the active unit of work, or <see langword="null"/> when none is open.</summary>
    protected IMotteUnitOfWork? CurrentUnitOfWork => UnitOfWorkManager.Current;

    /// <summary>Gets the identifier generator.</summary>
    protected IMotteIdGenerator IdGenerator =>
        LazyServiceProvider.LazyGetRequiredService<IMotteIdGenerator>();

    /// <summary>Gets the logger factory, or a no-op factory when logging is not registered.</summary>
    protected ILoggerFactory LoggerFactory =>
        LazyServiceProvider.LazyGetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;

    /// <summary>Gets a logger named after the concrete service type.</summary>
    protected ILogger Logger =>
        LazyServiceProvider.LazyGetService<ILogger>(provider =>
            (provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance)
                .CreateLogger(GetType().FullName ?? GetType().Name));

    /// <summary>Gets the permission checker used by <see cref="CheckPolicyAsync"/>.</summary>
    protected IMottePermissionChecker PermissionChecker =>
        LazyServiceProvider.LazyGetRequiredService<IMottePermissionChecker>();

    /// <summary>Resolves the strongly typed mapper for a source and destination pair.</summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <typeparam name="TDestination">The destination type.</typeparam>
    /// <returns>The mapper registered for the pair.</returns>
    protected IMotteObjectMapper<TSource, TDestination> GetObjectMapper<TSource, TDestination>() =>
        LazyServiceProvider.LazyGetRequiredService<IMotteObjectMapper<TSource, TDestination>>();

    /// <summary>Resolves the strongly typed in-place updater for a source and destination pair.</summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <typeparam name="TDestination">The existing destination type.</typeparam>
    /// <returns>The updater registered for the pair.</returns>
    protected IMotteObjectUpdater<TSource, TDestination> GetObjectUpdater<
        TSource,
        TDestination
    >() => LazyServiceProvider.LazyGetRequiredService<IMotteObjectUpdater<TSource, TDestination>>();

    /// <summary>Maps a source instance to a new destination instance.</summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <typeparam name="TDestination">The destination type.</typeparam>
    /// <param name="source">The source instance.</param>
    /// <returns>The mapped destination instance.</returns>
    protected TDestination Map<TSource, TDestination>(
        TSource source
    ) =>
        GetObjectMapper<TSource, TDestination>().Map(source);

    /// <summary>Maps a source instance onto an existing destination instance.</summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <typeparam name="TDestination">The destination type.</typeparam>
    /// <param name="source">The source instance.</param>
    /// <param name="destination">The destination instance to update.</param>
    protected void Map<TSource, TDestination>(
        TSource source,
        TDestination destination
    ) =>
        GetObjectUpdater<TSource, TDestination>().Map(source, destination);

    /// <summary>
    /// Checks a permission policy and throws <see cref="MotteForbiddenException"/> when it is not granted.
    /// </summary>
    /// <param name="policyName">Permission name to check; an empty or null name does nothing.</param>
    /// <param name="cancellationToken">Cancels the permission check.</param>
    /// <returns>A task that completes when the permission is granted.</returns>
    protected virtual async Task CheckPolicyAsync(
        string? policyName,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrEmpty(policyName))
        {
            return;
        }

        if (!await PermissionChecker.IsGrantedAsync(policyName!, cancellationToken))
        {
            throw new MotteForbiddenException(
                "Authz.PermissionDenied",
                $"The subject does not hold '{policyName}'.",
                policyName
            );
        }
    }
}
