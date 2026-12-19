using System.Net;
using System.Net.Sockets;

namespace Motte.Core.Tests;

/// <summary>
/// A loopback TCP relay in front of the live broker, so a test can drop every client connection and refuse
/// new ones for a moment without restarting the shared server.
/// </summary>
sealed class TcpRelay : IAsyncDisposable
{
    readonly string _host;
    readonly int _port;
    readonly TcpListener _listener;
    readonly CancellationTokenSource _cts = new();
    readonly List<TcpClient> _clients = [];
    readonly Task _acceptLoop;
    volatile bool _accepting = true;
    int _accepted;

    public TcpRelay(string host, int port)
    {
        _host = host;
        _port = port;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = AcceptLoopAsync();
    }

    public int Port { get; }

    public int AcceptedCount => Volatile.Read(ref _accepted);

    public void Drop()
    {
        _accepting = false;
        List<TcpClient> clients;
        lock (_clients)
        {
            clients = [.. _clients];
            _clients.Clear();
        }

        foreach (var client in clients)
        {
            client.Dispose();
        }
    }

    public void Restore() => _accepting = true;

    async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient downstream;
            try
            {
                downstream = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (Exception) when (_cts.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (!_accepting)
            {
                downstream.Dispose();
                continue;
            }

            var upstream = new TcpClient();
            try
            {
                await upstream.ConnectAsync(_host, _port, _cts.Token);
            }
            catch
            {
                downstream.Dispose();
                upstream.Dispose();
                continue;
            }

            lock (_clients)
            {
                if (!_accepting)
                {
                    downstream.Dispose();
                    upstream.Dispose();
                    continue;
                }

                _clients.Add(downstream);
                _clients.Add(upstream);
            }

            Interlocked.Increment(ref _accepted);
            _ = PumpAsync(downstream, upstream);
        }
    }

    static async Task PumpAsync(TcpClient downstream, TcpClient upstream)
    {
        try
        {
            var clientStream = downstream.GetStream();
            var serverStream = upstream.GetStream();
            await Task.WhenAny(
                clientStream.CopyToAsync(serverStream),
                serverStream.CopyToAsync(clientStream));
        }
        catch
        {
        }
        finally
        {
            downstream.Dispose();
            upstream.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        Drop();
        try
        {
            await _acceptLoop;
        }
        catch
        {
        }

        _cts.Dispose();
    }
}
