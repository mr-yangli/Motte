using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Motte.Id;
using Motte.MultiTenancy;
using Motte.Uow;

namespace Motte.Domain.Services;

/// <summary>
/// Base class for domain services with lazy access to the current tenant, unit of work, identifier generator,
/// clock, and logging.
/// </summary>
public abstract class DomainService : IDomainService
{
    /// <summary>Creates the base service over the current scope's service provider.</summary>
    /// <param name="services">Scoped service provider used to resolve execution-context services.</param>
    protected DomainService(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        Services = services;
    }

    /// <summary>Gets the scoped service provider.</summary>
    protected IServiceProvider Services { get; }

    /// <summary>Gets the ambient tenant context.</summary>
    protected ICurrentTenant CurrentTenant => field ??= Services.GetRequiredService<ICurrentTenant>();

    /// <summary>Gets the unit of work manager.</summary>
    protected IMotteUnitOfWorkManager UnitOfWorkManager => field ??= Services.GetRequiredService<IMotteUnitOfWorkManager>();

    /// <summary>Gets the active unit of work, or <see langword="null"/> when none is open.</summary>
    protected IMotteUnitOfWork? CurrentUnitOfWork => UnitOfWorkManager.Current;

    /// <summary>Gets the identifier generator.</summary>
    protected IMotteIdGenerator IdGenerator => field ??= Services.GetRequiredService<IMotteIdGenerator>();

    /// <summary>Gets the framework clock, falling back to the system time provider when none is registered.</summary>
    protected TimeProvider Clock => field ??= Services.GetService<TimeProvider>() ?? TimeProvider.System;

    /// <summary>Gets the logger factory, or a no-op factory when logging is not registered.</summary>
    protected ILoggerFactory LoggerFactory =>
        field ??= Services.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;

    /// <summary>Gets a logger named after the concrete service type.</summary>
    protected ILogger Logger =>
        field ??= LoggerFactory.CreateLogger(GetType().FullName ?? GetType().Name);
}
