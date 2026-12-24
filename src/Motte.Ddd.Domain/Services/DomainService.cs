using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Motte.DependencyInjection;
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
    /// <summary>Gets or sets the lazy service provider injected by the container after construction.</summary>
    [MotteInject]
    public IMotteLazyServiceProvider LazyServiceProvider { get; set; } = default!;

    /// <summary>Gets the ambient tenant context.</summary>
    protected ICurrentTenant CurrentTenant => LazyServiceProvider.LazyGetRequiredService<ICurrentTenant>();

    /// <summary>Gets the unit of work manager.</summary>
    protected IMotteUnitOfWorkManager UnitOfWorkManager => LazyServiceProvider.LazyGetRequiredService<IMotteUnitOfWorkManager>();

    /// <summary>Gets the active unit of work, or <see langword="null"/> when none is open.</summary>
    protected IMotteUnitOfWork? CurrentUnitOfWork => UnitOfWorkManager.Current;

    /// <summary>Gets the identifier generator.</summary>
    protected IMotteIdGenerator IdGenerator => LazyServiceProvider.LazyGetRequiredService<IMotteIdGenerator>();

    /// <summary>Gets the framework clock, falling back to the system time provider when none is registered.</summary>
    protected TimeProvider Clock => LazyServiceProvider.LazyGetService<TimeProvider>() ?? TimeProvider.System;

    /// <summary>Gets the logger factory, or a no-op factory when logging is not registered.</summary>
    protected ILoggerFactory LoggerFactory =>
        LazyServiceProvider.LazyGetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;

    /// <summary>Gets a logger named after the concrete service type.</summary>
    protected ILogger Logger =>
        LazyServiceProvider.LazyGetService<ILogger>(provider =>
            (provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance)
                .CreateLogger(GetType().FullName ?? GetType().Name));
}
