using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Motte.EventBus;
using Motte.Modularity;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the local integration event path from docs/messaging.md P1: envelope dispatch, the bounded queue,
/// handler ordering, retries, and the dead-letter record.
/// </summary>
public sealed class MotteIntegrationEventBusTests
{
    static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        return condition();
    }

    static IHost BuildHost(
        Action<IServiceCollection>? configureServices = null,
        Action<MotteEventBusOptions>? configureOptions = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<IntegrationJournal>();
        builder.Services.AddMotteApplication<IntegrationHostModule>();
        if (configureOptions is not null)
        {
            builder.Services.Configure(configureOptions);
        }

        configureServices?.Invoke(builder.Services);
        return builder.Build();
    }

    [Fact]
    public void HandlerActivationUsesASelfRegisteredImplementation()
    {
        var services = new ServiceCollection();
        var instance = new SingletonMarkerHandler();
        services.AddSingleton(instance);
        services.AddScoped<IMotteIntegrationEventHandler<OrderPlacedIntegrationEvent>, SingletonMarkerHandler>();
        var registry = new MotteIntegrationEventHandlerRegistry(services);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var candidate = Assert.Single(registry.For(typeof(OrderPlacedIntegrationEvent)));
        Assert.Same(instance, candidate.Activate(provider, null));
    }

    [Fact]
    public async Task PublishDeliversThroughTheBoundedLocalQueueToRegisteredHandlers()
    {
        using var host = BuildHost(services =>
            services.AddMotteIntegrationEventHandler<OrderPlacedIntegrationEvent, RecordingIntegrationHandler>());
        var journal = host.Services.GetRequiredService<IntegrationJournal>();
        await host.StartAsync(TestContext.Current.CancellationToken);

        using (var scope = host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                .PublishAsync(new OrderPlacedIntegrationEvent("A-1", 42), TestContext.Current.CancellationToken);
        }

        Assert.True(await WaitUntilAsync(() => journal.Entries.Contains("order:A-1:42")));
    }

    [Fact]
    public async Task AHandlerRegisteredOnlyByConventionIsDiscovered()
    {
        using var host = BuildHost();
        await host.StartAsync(TestContext.Current.CancellationToken);
        Interlocked.Exchange(ref ConventionIntegrationHandler.Runs, 0);

        using (var scope = host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                .PublishAsync(new ConventionIntegrationEvent("conv"), TestContext.Current.CancellationToken);
        }

        Assert.True(await WaitUntilAsync(() => Volatile.Read(ref ConventionIntegrationHandler.Runs) == 1));
    }

    [Fact]
    public async Task MultipleHandlersRunInRegistrationOrder()
    {
        using var host = BuildHost(services =>
        {
            services.AddMotteIntegrationEventHandler<OrderPlacedIntegrationEvent, FirstIntegrationHandler>();
            services.AddMotteIntegrationEventHandler<OrderPlacedIntegrationEvent, SecondIntegrationHandler>();
        });
        var journal = host.Services.GetRequiredService<IntegrationJournal>();
        await host.StartAsync(TestContext.Current.CancellationToken);

        using (var scope = host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                .PublishAsync(new OrderPlacedIntegrationEvent("ordered", 1), TestContext.Current.CancellationToken);
        }

        Assert.True(await WaitUntilAsync(() => journal.Entries.Contains("second:ordered")));
        var entries = journal.Entries.ToArray();
        Assert.True(Array.IndexOf(entries, "first:ordered") < Array.IndexOf(entries, "second:ordered"));
    }

    [Fact]
    public async Task AFullQueueWithWaitModeHoldsThePublishUntilCapacityFrees()
    {
        using var host = BuildHost(configureOptions: options =>
        {
            options.LocalQueueCapacity = 1;
            options.LocalQueueFullMode = MotteLocalQueueFullMode.Wait;
        });
        using var scope = host.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>();
        var token = TestContext.Current.CancellationToken;

        await bus.PublishAsync(new OrderPlacedIntegrationEvent("first", 1), token);
        var second = bus.PublishAsync(new OrderPlacedIntegrationEvent("second", 2), token).AsTask();
        await Task.Delay(50, token);
        Assert.False(second.IsCompleted);

        await host.StartAsync(token);
        await second.WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.True(second.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task ShutdownWaitsForTheInFlightDeliveryToDrain()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var host = BuildHost(services =>
        {
            services.AddSingleton(release);
            services.AddMotteIntegrationEventHandler<OrderPlacedIntegrationEvent, BlockingIntegrationHandler>();
        });
        var journal = host.Services.GetRequiredService<IntegrationJournal>();
        var token = TestContext.Current.CancellationToken;
        await host.StartAsync(token);

        using (var scope = host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                .PublishAsync(new OrderPlacedIntegrationEvent("draining", 7), token);
        }

        Assert.True(await WaitUntilAsync(() => journal.Entries.Contains("blocking-started:draining")));
        var stopping = host.StopAsync(CancellationToken.None);
        await Task.Delay(100, token);
        Assert.False(stopping.IsCompleted);

        release.SetResult();
        await stopping.WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.Contains("drained:draining", journal.Entries);
    }

    [Fact]
    public async Task AFullQueueRejectsWhenConfiguredAndNeverGrows()
    {
        // The hosted worker is deliberately not started: nothing drains the capacity-one queue, so the second
        // publish is the full-queue path rather than a race.
        using var host = BuildHost(configureOptions: options =>
        {
            options.LocalQueueCapacity = 1;
            options.LocalQueueFullMode = MotteLocalQueueFullMode.Reject;
        });
        using var scope = host.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>();

        await bus.PublishAsync(new OrderPlacedIntegrationEvent("one", 1), TestContext.Current.CancellationToken);
        var exception = await Assert.ThrowsAsync<MotteEventQueueFullException>(async () =>
            await bus.PublishAsync(new OrderPlacedIntegrationEvent("two", 2), TestContext.Current.CancellationToken));
        Assert.Equal(1, exception.Capacity);
    }

    [Fact]
    public async Task AFailedDeliveryIsRetriedThenRecordedAsDeadLetter()
    {
        using var host = BuildHost(
            services => services.AddMotteIntegrationEventHandler<OrderPlacedIntegrationEvent, PoisonIntegrationHandler>(),
            options =>
            {
                options.LocalMaxDeliveryAttempts = 2;
                options.LocalRetryDelay = TimeSpan.FromMilliseconds(5);
            });
        var deadLetters = host.Services.GetRequiredService<MotteLocalDeadLetterQueue>();
        await host.StartAsync(TestContext.Current.CancellationToken);

        using (var scope = host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                .PublishAsync(new OrderPlacedIntegrationEvent("doomed", 9), TestContext.Current.CancellationToken);
        }

        Assert.True(await WaitUntilAsync(() => deadLetters.Snapshot().Count == 1));
        var entry = Assert.Single(deadLetters.Snapshot());
        Assert.Equal(2, entry.Attempts);
        Assert.Equal(MotteIntegrationEventName.For<OrderPlacedIntegrationEvent>(), entry.Envelope.EventName);
        Assert.Contains("poison", entry.Exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailedAttemptThatSucceedsOnRetryIsDeliveredOnce()
    {
        using var host = BuildHost(
            services => services.AddMotteIntegrationEventHandler<OrderPlacedIntegrationEvent, FlakyIntegrationHandler>(),
            options =>
            {
                options.LocalMaxDeliveryAttempts = 3;
                options.LocalRetryDelay = TimeSpan.FromMilliseconds(5);
            });
        var journal = host.Services.GetRequiredService<IntegrationJournal>();
        await host.StartAsync(TestContext.Current.CancellationToken);

        using (var scope = host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                .PublishAsync(new OrderPlacedIntegrationEvent("flaky", 3), TestContext.Current.CancellationToken);
        }

        Assert.True(await WaitUntilAsync(() => journal.Entries.Contains("flaky-ok:flaky")));
        Assert.Single(journal.Entries, static entry => entry == "flaky-fail:flaky");
        Assert.Single(journal.Entries, static entry => entry == "flaky-ok:flaky");
    }

    public sealed record OrderPlacedIntegrationEvent(string OrderId, int Amount) : IMotteIntegrationEvent;

    public sealed record ConventionIntegrationEvent(string Name) : IMotteIntegrationEvent;

    /// <summary>Public so the convention scan finds it; no test registers it by hand.</summary>
    public sealed class ConventionIntegrationHandler : IMotteIntegrationEventHandler<ConventionIntegrationEvent>
    {
        public static int Runs;

        public ValueTask HandleAsync(ConventionIntegrationEvent eventData, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Runs);
            return ValueTask.CompletedTask;
        }
    }

    sealed class IntegrationJournal
    {
        readonly ConcurrentQueue<string> _entries = new();

        public IReadOnlyCollection<string> Entries => _entries;

        public void Add(string entry) => _entries.Enqueue(entry);
    }

    sealed class RecordingIntegrationHandler(IntegrationJournal journal)
        : IMotteIntegrationEventHandler<OrderPlacedIntegrationEvent>
    {
        public ValueTask HandleAsync(OrderPlacedIntegrationEvent eventData, CancellationToken cancellationToken)
        {
            journal.Add($"order:{eventData.OrderId}:{eventData.Amount}");
            return ValueTask.CompletedTask;
        }
    }

    sealed class SingletonMarkerHandler : IMotteIntegrationEventHandler<OrderPlacedIntegrationEvent>
    {
        public ValueTask HandleAsync(OrderPlacedIntegrationEvent eventData, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }

    sealed class FirstIntegrationHandler(IntegrationJournal journal)
        : IMotteIntegrationEventHandler<OrderPlacedIntegrationEvent>
    {
        public ValueTask HandleAsync(OrderPlacedIntegrationEvent eventData, CancellationToken cancellationToken)
        {
            journal.Add($"first:{eventData.OrderId}");
            return ValueTask.CompletedTask;
        }
    }

    sealed class SecondIntegrationHandler(IntegrationJournal journal)
        : IMotteIntegrationEventHandler<OrderPlacedIntegrationEvent>
    {
        public ValueTask HandleAsync(OrderPlacedIntegrationEvent eventData, CancellationToken cancellationToken)
        {
            journal.Add($"second:{eventData.OrderId}");
            return ValueTask.CompletedTask;
        }
    }

    sealed class PoisonIntegrationHandler : IMotteIntegrationEventHandler<OrderPlacedIntegrationEvent>
    {
        public ValueTask HandleAsync(OrderPlacedIntegrationEvent eventData, CancellationToken cancellationToken)
            => throw new InvalidOperationException("poison event");
    }

    sealed class BlockingIntegrationHandler(IntegrationJournal journal, TaskCompletionSource release)
        : IMotteIntegrationEventHandler<OrderPlacedIntegrationEvent>
    {
        public async ValueTask HandleAsync(OrderPlacedIntegrationEvent eventData, CancellationToken cancellationToken)
        {
            journal.Add($"blocking-started:{eventData.OrderId}");
            await release.Task.WaitAsync(cancellationToken);
            journal.Add($"drained:{eventData.OrderId}");
        }
    }

    sealed class FlakyIntegrationHandler(IntegrationJournal journal)
        : IMotteIntegrationEventHandler<OrderPlacedIntegrationEvent>
    {
        static int _attempts;

        public ValueTask HandleAsync(OrderPlacedIntegrationEvent eventData, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _attempts) == 1)
            {
                journal.Add($"flaky-fail:{eventData.OrderId}");
                throw new InvalidOperationException("first attempt fails");
            }

            journal.Add($"flaky-ok:{eventData.OrderId}");
            return ValueTask.CompletedTask;
        }
    }

    [DependsOn(typeof(MotteEventBusModule))]
    sealed class IntegrationHostModule : MotteModule;
}
