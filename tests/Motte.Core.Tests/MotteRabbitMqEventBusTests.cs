using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Motte.EventBus;
using Motte.EventBus.RabbitMq;
using Motte.Health;
using Motte.Modularity;
using Motte.Results;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the RabbitMQ provider from docs/messaging.md P3 against a live broker: publisher confirms, ack after
/// the handler completes, and the bounded retry queue that eventually parks a poison message in the dead-letter
/// queue with its retry count and exception headers.
/// </summary>
public sealed class MotteRabbitMqEventBusTests
{
    static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        return condition();
    }

    static async Task WaitForQueueAsync(string connection, string queueName, CancellationToken cancellationToken)
    {
        await using var rabbit = await RabbitMqTarget.CreateFactory(connection)
            .CreateConnectionAsync("motte-test-wait", cancellationToken);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            await using var channel = await rabbit.CreateChannelAsync(cancellationToken: cancellationToken);
            try
            {
                await channel.QueueDeclarePassiveAsync(queueName, cancellationToken);
                return;
            }
            catch (OperationInterruptedException)
            {
                await Task.Delay(50, cancellationToken);
            }
        }

        throw new TimeoutException($"Queue {queueName} was not declared by the consumer in time.");
    }

    static IHost BuildHost(
        string connection,
        string exchange,
        string clientName,
        Action<IServiceCollection>? configureServices = null,
        Action<MotteRabbitMqOptions>? configureOptions = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<LiveJournal>();
        builder.Services.AddMotteApplication<RabbitHostModule>();
        builder.Services.Configure<MotteRabbitMqOptions>(options =>
        {
            options.ConnectionString = connection;
            options.ClientName = clientName;
            options.ExchangeName = exchange;
            options.ReconnectDelay = TimeSpan.FromMilliseconds(200);
            configureOptions?.Invoke(options);
        });
        configureServices?.Invoke(builder.Services);
        return builder.Build();
    }

    static async Task DeleteTopologyAsync(string connection, string exchange, string clientName, string[] queues)
    {
        try
        {
            await using var rabbit = await RabbitMqTarget.CreateFactory(connection)
                .CreateConnectionAsync("motte-test-cleanup", CancellationToken.None);
            foreach (var queue in queues)
            {
                try
                {
                    await using var channel = await rabbit.CreateChannelAsync(cancellationToken: CancellationToken.None);
                    await channel.QueueDeleteAsync(queue, cancellationToken: CancellationToken.None);
                }
                catch
                {
                }
            }

            try
            {
                await using var channel = await rabbit.CreateChannelAsync(cancellationToken: CancellationToken.None);
                await channel.ExchangeDeleteAsync(exchange, cancellationToken: CancellationToken.None);
            }
            catch
            {
            }
        }
        catch
        {
        }
    }

    static string HeaderText(IDictionary<string, object?>? headers, string key)
    {
        if (headers is null || !headers.TryGetValue(key, out var value))
        {
            return string.Empty;
        }

        return value switch
        {
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            null => string.Empty,
            _ => value.ToString() ?? string.Empty,
        };
    }

    [Fact]
    public async Task PublishIsConfirmedAndDeliveredToARegisteredHandler()
    {
        await RabbitMqTarget.SkipUnlessAvailableAsync();
        var connection = RabbitMqTarget.ConnectionString!;
        var suffix = Guid.NewGuid().ToString("N");
        var exchange = $"motte.test.{suffix}";
        var clientName = $"motte.test.{suffix}";
        var token = TestContext.Current.CancellationToken;

        using var host = BuildHost(
            connection,
            exchange,
            clientName,
            services => services.AddMotteIntegrationEventHandler<LiveBoxEvent, LiveBoxHandler>());
        var journal = host.Services.GetRequiredService<LiveJournal>();
        try
        {
            await host.StartAsync(token);
            await WaitForQueueAsync(connection, clientName, token);

            using (var scope = host.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                    .PublishAsync(new LiveBoxEvent("delivered"), token);
            }

            Assert.True(await WaitUntilAsync(() => journal.Entries.Contains("live:delivered")));
            var probe = Assert.Single(
                host.Services.GetServices<IMotteDependencyProbe>(), static candidate => candidate.Name == "rabbitmq");
            Assert.True((await probe.CheckAsync(token)).IsSuccess);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
            await DeleteTopologyAsync(connection, exchange, clientName, [clientName, clientName + ".retry", clientName + ".dead"]);
        }
    }

    [Fact]
    public async Task AFailingHandlerRetriesThroughTheDelayQueueThenDeadLetters()
    {
        await RabbitMqTarget.SkipUnlessAvailableAsync();
        var connection = RabbitMqTarget.ConnectionString!;
        var suffix = Guid.NewGuid().ToString("N");
        var exchange = $"motte.test.{suffix}";
        var clientName = $"motte.test.{suffix}";
        var token = TestContext.Current.CancellationToken;

        using var host = BuildHost(
            connection,
            exchange,
            clientName,
            services => services.AddMotteIntegrationEventHandler<LiveBoxEvent, PoisonLiveBoxHandler>(),
            options =>
            {
                options.RetryEnabled = true;
                options.MaxRetryCount = 1;
                options.RetryIntervalMilliseconds = [50];
            });
        var journal = host.Services.GetRequiredService<LiveJournal>();
        try
        {
            await host.StartAsync(token);
            await WaitForQueueAsync(connection, clientName, token);

            using (var scope = host.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                    .PublishAsync(new LiveBoxEvent("poison"), token);
            }

            Assert.True(await WaitUntilAsync(() => journal.Attempts >= 2));
            Assert.Equal(2, journal.Attempts);

            BasicGetResult? dead = null;
            await using var deadConnection = await RabbitMqTarget.CreateFactory(connection)
                .CreateConnectionAsync("motte-test-dead-probe", token);
            await using var deadChannel = await deadConnection.CreateChannelAsync(cancellationToken: token);
            Assert.True(await WaitUntilAsync(() => (dead = deadChannel.BasicGetAsync(clientName + ".dead", true, token).GetAwaiter().GetResult()) is not null, TimeSpan.FromSeconds(10)));
            var body = Encoding.UTF8.GetString(dead!.Body.Span);
            Assert.Contains("poison", body, StringComparison.Ordinal);
            Assert.Equal("2", HeaderText(dead.BasicProperties.Headers, "x-retry-count"));
            Assert.Equal(MotteIntegrationEventName.For<LiveBoxEvent>(), HeaderText(dead.BasicProperties.Headers, "x-original-routing-key"));
            Assert.Contains("dead-letter poison", HeaderText(dead.BasicProperties.Headers, "x-exception-message"), StringComparison.Ordinal);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
            await DeleteTopologyAsync(connection, exchange, clientName, [clientName, clientName + ".retry", clientName + ".dead"]);
        }
    }

    [Fact]
    public async Task TheConsumerReconnectsAfterTheBrokerConnectionDrops()
    {
        await RabbitMqTarget.SkipUnlessAvailableAsync();
        var connection = RabbitMqTarget.ConnectionString!;
        var broker = new Uri(connection);
        await using var relay = new TcpRelay(broker.Host, broker.Port);
        var relayed = new UriBuilder(broker) { Host = "127.0.0.1", Port = relay.Port }.Uri.ToString();
        var suffix = Guid.NewGuid().ToString("N");
        var exchange = $"motte.test.{suffix}";
        var clientName = $"motte.test.{suffix}";
        var token = TestContext.Current.CancellationToken;

        using var host = BuildHost(
            relayed,
            exchange,
            clientName,
            services => services.AddMotteIntegrationEventHandler<LiveBoxEvent, LiveBoxHandler>());
        var journal = host.Services.GetRequiredService<LiveJournal>();
        try
        {
            await host.StartAsync(token);
            await WaitForQueueAsync(connection, clientName, token);

            using (var scope = host.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                    .PublishAsync(new LiveBoxEvent("before-reconnect"), token);
            }

            Assert.True(await WaitUntilAsync(() => journal.Entries.Contains("live:before-reconnect")));
            var acceptedBeforeDrop = relay.AcceptedCount;
            relay.Drop();
            await Task.Delay(300, token);
            relay.Restore();
            Assert.True(await WaitUntilAsync(() => relay.AcceptedCount > acceptedBeforeDrop, TimeSpan.FromSeconds(10)));

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (!journal.Entries.Contains("live:after-reconnect") && DateTime.UtcNow < deadline)
            {
                try
                {
                    using var scope = host.Services.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                        .PublishAsync(new LiveBoxEvent("after-reconnect"), token);
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    // The publisher connection was dropped too; its next attempt rebuilds it.
                }

                await Task.Delay(150, token);
            }

            Assert.Contains("live:after-reconnect", journal.Entries);
        }
        finally
        {
            relay.Restore();
            await host.StopAsync(CancellationToken.None);
            await DeleteTopologyAsync(connection, exchange, clientName, [clientName, clientName + ".retry", clientName + ".dead"]);
        }
    }

    [Fact]
    public async Task DeadLetterReplaySendsTheMessageBackThroughTheExchange()
    {
        await RabbitMqTarget.SkipUnlessAvailableAsync();
        var connection = RabbitMqTarget.ConnectionString!;
        var suffix = Guid.NewGuid().ToString("N");
        var exchange = $"motte.test.{suffix}";
        var clientName = $"motte.test.{suffix}";
        var token = TestContext.Current.CancellationToken;
        var gate = new ReplayGate { Fail = true };

        using var host = BuildHost(
            connection,
            exchange,
            clientName,
            services =>
            {
                services.AddSingleton(gate);
                services.AddMotteIntegrationEventHandler<LiveBoxEvent, ToggleLiveBoxHandler>();
            },
            options =>
            {
                options.RetryEnabled = true;
                options.MaxRetryCount = 0;
            });
        var journal = host.Services.GetRequiredService<LiveJournal>();
        try
        {
            await host.StartAsync(token);
            await WaitForQueueAsync(connection, clientName, token);
            using (var scope = host.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                    .PublishAsync(new LiveBoxEvent("replay-me"), token);
            }

            await using (var probe = await RabbitMqTarget.CreateFactory(connection)
                .CreateConnectionAsync("motte-test-dead-count", token))
            await using (var probeChannel = await probe.CreateChannelAsync(cancellationToken: token))
            {
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
                uint count = 0;
                while (DateTime.UtcNow < deadline)
                {
                    var declared = await probeChannel.QueueDeclarePassiveAsync(clientName + ".dead", token);
                    count = declared.MessageCount;
                    if (count > 0)
                    {
                        break;
                    }

                    await Task.Delay(100, token);
                }

                Assert.Equal(1u, count);
            }

            gate.Fail = false;
            var replayer = host.Services.GetRequiredService<RabbitMqDeadLetterReplayer>();
            var result = await replayer.ReplayAsync(
                maxMessages: 10,
                beforeRepublish: (envelope, _) =>
                {
                    journal.Add($"replaying:{envelope.MessageId}");
                    return ValueTask.CompletedTask;
                },
                cancellationToken: token);

            Assert.Equal(new MotteDeadLetterReplayResult(1, 0), result);
            Assert.True(await WaitUntilAsync(() => journal.Entries.Contains("recovered:replay-me")));
            Assert.Contains(journal.Entries, static entry => entry.StartsWith("replaying:", StringComparison.Ordinal));
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
            await DeleteTopologyAsync(connection, exchange, clientName, [clientName, clientName + ".retry", clientName + ".dead"]);
        }
    }

    [Fact]
    public async Task ProbeReportsAnUnavailableBrokerWithoutLeakingTheConnectionString()
    {
        var probe = new MotteRabbitMqProbe(Microsoft.Extensions.Options.Options.Create(new MotteRabbitMqOptions
        {
            ConnectionString = "amqp://probe-user:probe-sentinel-secret@127.0.0.1:1/",
            ClientName = "probe-client",
        }));

        var result = await probe.CheckAsync(TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal("Health.RabbitMqUnavailable", result.Error.Code);
        Assert.DoesNotContain("probe-sentinel-secret", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OptionsValidateRejectsMissingRoutingSettings()
    {
        Assert.ThrowsAny<ArgumentException>(() => new MotteRabbitMqOptions().Validate());
        Assert.ThrowsAny<ArgumentException>(() => new MotteRabbitMqOptions
        {
            ConnectionString = "amqp://guest:guest@localhost:5672/",
            ClientName = "client",
            PrefetchCount = 0,
        }.Validate());
        Assert.ThrowsAny<ArgumentException>(() => new MotteRabbitMqOptions
        {
            ConnectionString = "amqp://guest:guest@localhost:5672/",
            ClientName = "client",
            RetryIntervalMilliseconds = [100, -1],
        }.Validate());
        Assert.ThrowsAny<ArgumentException>(() => new MotteRabbitMqOptions
        {
            ConnectionString = "not-a-broker-uri",
            ClientName = "client",
        }.Validate());
        Assert.ThrowsAny<ArgumentException>(() => new MotteRabbitMqOptions
        {
            ConnectionString = "http://guest:guest@localhost:5672/",
            ClientName = "client",
        }.Validate());
        Assert.ThrowsAny<ArgumentException>(() => new MotteRabbitMqOptions
        {
            ConnectionString = "amqp://guest:guest@localhost:5672/",
            ClientName = "client",
            RetryQueueSuffix = " ",
        }.Validate());
        Assert.ThrowsAny<ArgumentException>(() => new MotteRabbitMqOptions
        {
            ConnectionString = "amqp://guest:guest@localhost:5672/",
            ClientName = "client",
            DeadLetterQueueSuffix = ".retry",
        }.Validate());
    }

    public sealed record LiveBoxEvent(string Name) : IMotteIntegrationEvent;

    sealed class LiveJournal
    {
        readonly ConcurrentQueue<string> _entries = new();
        int _attempts;

        public IReadOnlyCollection<string> Entries => _entries;

        public int Attempts => Volatile.Read(ref _attempts);

        public void Add(string entry) => _entries.Enqueue(entry);

        public void RecordAttempt() => Interlocked.Increment(ref _attempts);
    }

    sealed class LiveBoxHandler(LiveJournal journal) : IMotteIntegrationEventHandler<LiveBoxEvent>
    {
        public ValueTask HandleAsync(LiveBoxEvent eventData, CancellationToken cancellationToken)
        {
            journal.Add($"live:{eventData.Name}");
            return ValueTask.CompletedTask;
        }
    }

    sealed class PoisonLiveBoxHandler(LiveJournal journal) : IMotteIntegrationEventHandler<LiveBoxEvent>
    {
        public ValueTask HandleAsync(LiveBoxEvent eventData, CancellationToken cancellationToken)
        {
            journal.RecordAttempt();
            throw new InvalidOperationException("dead-letter poison");
        }
    }

    sealed class ReplayGate
    {
        public volatile bool Fail;
    }

    sealed class ToggleLiveBoxHandler(LiveJournal journal, ReplayGate gate) : IMotteIntegrationEventHandler<LiveBoxEvent>
    {
        public ValueTask HandleAsync(LiveBoxEvent eventData, CancellationToken cancellationToken)
        {
            if (gate.Fail)
            {
                throw new InvalidOperationException("replay poison");
            }

            journal.Add($"recovered:{eventData.Name}");
            return ValueTask.CompletedTask;
        }
    }

    [DependsOn(typeof(MotteEventBusRabbitMqModule))]
    sealed class RabbitHostModule : MotteModule;
}
