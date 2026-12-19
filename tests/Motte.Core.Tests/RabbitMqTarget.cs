using RabbitMQ.Client;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Shared probe for tests that need a live RabbitMQ broker.
/// </summary>
/// <remarks>
/// Resolution order matches <see cref="LiveDbTargets"/>: <c>MOTTE_RABBITMQ_CONNECTION</c> first, then
/// <c>motte-test.rabbitmq.connection.local.txt</c> at this repository's root. An unreachable broker skips the
/// live tests instead of passing without having checked anything.
/// </remarks>
static class RabbitMqTarget
{
    static readonly Lazy<Task<bool>> Available = new(() => ProbeAsync());

    internal static string? ConnectionString
    {
        get
        {
            var fromEnv = Environment.GetEnvironmentVariable("MOTTE_RABBITMQ_CONNECTION");
            return !string.IsNullOrWhiteSpace(fromEnv) ? fromEnv.Trim() : ReadFile();
        }
    }

    internal static async Task SkipUnlessAvailableAsync()
    {
        var connection = ConnectionString;
        if (connection is null)
        {
            Assert.Skip("未配置 RabbitMQ 活靶（环境变量或 motte-test.rabbitmq.connection.local.txt 都没有）。");
        }

        if (!await Available.Value)
        {
            Assert.Skip("RabbitMQ 活靶连不上，跳过消息队列实测。");
        }
    }

    internal static ConnectionFactory CreateFactory(string connectionString) => new()
    {
        Uri = new Uri(connectionString),
        RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
    };

    static async Task<bool> ProbeAsync()
    {
        var connectionString = ConnectionString;
        if (connectionString is null)
        {
            return false;
        }

        try
        {
            await using var connection = await CreateFactory(connectionString)
                .CreateConnectionAsync("motte-test-probe", TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);
            return connection.IsOpen;
        }
        catch (Exception)
        {
            return false;
        }
    }

    static string? ReadFile()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "motte-test.rabbitmq.connection.local.txt");
            if (!File.Exists(path))
            {
                continue;
            }

            var line = File.ReadLines(path).FirstOrDefault(candidate =>
                !candidate.StartsWith('#') && !string.IsNullOrWhiteSpace(candidate));
            if (line is not null)
            {
                return line.Trim();
            }
        }

        return null;
    }
}
