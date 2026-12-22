using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Motte.Application.Services;
using Motte.Authorization;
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
public abstract class ApplicationService : IApplicationService
{
    /// <summary>Creates the base service over the current scope's service provider.</summary>
    /// <param name="services">Scoped service provider that resolves execution-context and mapping services.</param>
    protected ApplicationService(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        Services = services;
    }

    /// <summary>Gets the scoped service provider.</summary>
    protected IServiceProvider Services { get; }

    /// <summary>Gets the ambient tenant context.</summary>
    protected ICurrentTenant CurrentTenant =>
        field ??= Services.GetRequiredService<ICurrentTenant>();

    /// <summary>Gets the ambient current user.</summary>
    protected ICurrentUser CurrentUser =>
        field ??= Services.GetRequiredService<ICurrentUser>();

    /// <summary>Gets the unit of work manager.</summary>
    protected IMotteUnitOfWorkManager UnitOfWorkManager =>
        field ??= Services.GetRequiredService<IMotteUnitOfWorkManager>();

    /// <summary>Gets the active unit of work, or <see langword="null"/> when none is open.</summary>
    protected IMotteUnitOfWork? CurrentUnitOfWork => UnitOfWorkManager.Current;

    /// <summary>Gets the identifier generator.</summary>
    protected IMotteIdGenerator IdGenerator =>
        field ??= Services.GetRequiredService<IMotteIdGenerator>();

    /// <summary>Gets the logger factory, or a no-op factory when logging is not registered.</summary>
    protected ILoggerFactory LoggerFactory =>
        field ??= Services.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;

    /// <summary>Gets a logger named after the concrete service type.</summary>
    protected ILogger Logger =>
        field ??= LoggerFactory.CreateLogger(GetType().FullName ?? GetType().Name);

    /// <summary>Gets the permission checker used by <see cref="CheckPolicyAsync"/>.</summary>
    protected IMottePermissionChecker PermissionChecker =>
        field ??= Services.GetRequiredService<IMottePermissionChecker>();

    /// <summary>Resolves the strongly typed mapper for a source and destination pair.</summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <typeparam name="TDestination">The destination type.</typeparam>
    /// <returns>The mapper registered for the pair.</returns>
    protected IMotteObjectMapper<TSource, TDestination> GetObjectMapper<TSource, TDestination>()
        => Services.GetRequiredService<IMotteObjectMapper<TSource, TDestination>>();

    /// <summary>Resolves the strongly typed in-place updater for a source and destination pair.</summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <typeparam name="TDestination">The existing destination type.</typeparam>
    /// <returns>The updater registered for the pair.</returns>
    protected IMotteObjectUpdater<TSource, TDestination> GetObjectUpdater<TSource, TDestination>()
        => Services.GetRequiredService<IMotteObjectUpdater<TSource, TDestination>>();

    /// <summary>Maps a source instance to a new destination instance.</summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <typeparam name="TDestination">The destination type.</typeparam>
    /// <param name="source">The source instance.</param>
    /// <returns>The mapped destination instance.</returns>
    protected TDestination Map<TSource, TDestination>(TSource source)
        => GetObjectMapper<TSource, TDestination>().Map(source);

    /// <summary>Maps a source instance onto an existing destination instance.</summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <typeparam name="TDestination">The destination type.</typeparam>
    /// <param name="source">The source instance.</param>
    /// <param name="destination">The destination instance to update.</param>
    protected void Map<TSource, TDestination>(TSource source, TDestination destination)
        => GetObjectUpdater<TSource, TDestination>().Map(source, destination);

    /// <summary>
    /// Checks a permission policy and throws <see cref="MotteForbiddenException"/> when it is not granted.
    /// </summary>
    /// <param name="policyName">Permission name to check; an empty or null name does nothing.</param>
    /// <param name="cancellationToken">Cancels the permission check.</param>
    /// <returns>A task that completes when the permission is granted.</returns>
    protected virtual async Task CheckPolicyAsync(string? policyName, CancellationToken cancellationToken = default)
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
                policyName);
        }
    }
}
