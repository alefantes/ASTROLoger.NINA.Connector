using ASTROLoger.NINA.Connector.Events;
using NUnit.Framework;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;

namespace ASTROLoger.NINA.Connector.Tests;

[TestFixture]
public sealed class SnapshotServerHardeningTests
{
    [Test]
    public async Task SlowClientDoesNotBlockAnotherRequest()
    {
        var store = new SnapshotStore();
        store.UpdateSession(new SessionSnapshot(0, false, 0, false, false).ToPayload());
        await using var server = new SnapshotServer(store);
        var port = await server.StartAsync(AvailablePort());

        using var slow = new TcpClient();
        await slow.ConnectAsync(IPAddress.Loopback, port);
        await slow.GetStream().WriteAsync(Encoding.ASCII.GetBytes(
            "GET /api/v1/session/current HTTP/1.1\r\nHost: localhost\r\n"));
        await Task.Delay(100);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        using var response = await http.GetAsync($"http://127.0.0.1:{port}/api/v1/session/current");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ConfiguredClientLimitQueuesRequestsUntilAHandlerFinishes()
    {
        var store = new SnapshotStore();
        store.UpdateSession(new SessionSnapshot(0, false, 0, false, false).ToPayload());
        await using var server = new SnapshotServer(store);
        var port = await server.StartAsync(AvailablePort(), maxConcurrentClients: 1);

        using var slow = new TcpClient();
        await slow.ConnectAsync(IPAddress.Loopback, port);
        await slow.GetStream().WriteAsync(Encoding.ASCII.GetBytes(
            "GET /api/v1/session/current HTTP/1.1\r\nHost: localhost\r\n"));
        await Task.Delay(100);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var nextRequest = http.GetAsync($"http://127.0.0.1:{port}/api/v1/session/current");
        await Task.Delay(100);
        Assert.That(nextRequest.IsCompleted, Is.False);

        slow.Dispose();
        using var response = await nextRequest;
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task OversizedRequestLineAndHeadersAreRejectedWithoutStoppingServer()
    {
        var store = new SnapshotStore();
        store.UpdateSession(new SessionSnapshot(0, false, 0, false, false).ToPayload());
        await using var server = new SnapshotServer(store);
        var port = await server.StartAsync(AvailablePort());

        var longLine = await SendRawAsync(port, $"GET /{new string('x', 8200)} HTTP/1.1\r\n\r\n");
        Assert.That(longLine, Does.StartWith("HTTP/1.1 414"));

        var longHeader = await SendRawAsync(port,
            $"GET /api/v1/session/current HTTP/1.1\r\nX-Test: {new string('x', 16400)}\r\n\r\n");
        Assert.That(longHeader, Does.StartWith("HTTP/1.1 431"));

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        using var response = await http.GetAsync($"http://127.0.0.1:{port}/api/v1/session/current");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task RequestLineLimitCountsTheLineTerminator()
    {
        var store = new SnapshotStore();
        store.UpdateSession(new SessionSnapshot(0, false, 0, false, false).ToPayload());
        await using var server = new SnapshotServer(store);
        var port = await server.StartAsync(AvailablePort());

        const string prefix = "GET /api/v1/session/current?x=";
        const string suffix = " HTTP/1.1\r\n";
        var accepted = prefix + new string('x', 8192 - prefix.Length - suffix.Length) + suffix + "\r\n";
        var rejected = prefix + new string('x', 8193 - prefix.Length - suffix.Length) + suffix + "\r\n";

        Assert.That(await SendRawAsync(port, accepted), Does.StartWith("HTTP/1.1 200"));
        Assert.That(await SendRawAsync(port, rejected), Does.StartWith("HTTP/1.1 414"));
    }

    [Test]
    public async Task FailedSerializationDoesNotStopOtherClients()
    {
        var store = new SnapshotStore();
        var badSession = new ObjectSessionPayload(
            "simple", false, "Bad target", "Bad target", double.NaN, 0,
            null, null, null, null, null, null, [], null, 0, null, null);
        store.UpdateSession(new SessionSnapshot(1, false, 0, false, false).ToPayload([badSession]));
        await using var server = new SnapshotServer(store);
        var port = await server.StartAsync(AvailablePort());
        var url = $"http://127.0.0.1:{port}/api/v1/session/current";

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        try
        {
            using var failed = await http.GetAsync(url);
            Assert.That(failed.IsSuccessStatusCode, Is.False);
        }
        catch (HttpRequestException) { }

        store.UpdateSession(new SessionSnapshot(0, false, 0, false, false).ToPayload());
        using var recovered = await http.GetAsync(url);
        Assert.That(recovered.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ConcurrentStartAndStopLeaveNoListenerAndDisposalBlocksRestart()
    {
        var store = new SnapshotStore();
        var server = new SnapshotServer(store);
        var port = AvailablePort();
        try
        {
            var changes = Enumerable.Range(0, 8).Select(index => Task.Run(async () =>
            {
                if (index % 2 == 0) await server.StartAsync(port);
                else await server.StopAsync();
            }));
            await Task.WhenAll(changes);
            await server.StopAsync();
            Assert.That(server.BoundPort, Is.Null);

            await server.DisposeAsync();
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await server.StartAsync(port));
        }
        finally { await server.DisposeAsync(); }
    }

    [Test]
    public async Task DisposeCompletesWithoutPumpingCallingSynchronizationContext()
    {
        await using var server = new SnapshotServer(new SnapshotStore());
        var port = await server.StartAsync(AvailablePort());
        using var slow = new TcpClient();
        await slow.ConnectAsync(IPAddress.Loopback, port);
        await slow.GetStream().WriteAsync(Encoding.ASCII.GetBytes("GET /api/v1/session/current"));

        var context = new PausedSynchronizationContext();
        var completed = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                server.DisposeAsync().AsTask().GetAwaiter().GetResult();
                completed.TrySetResult(null);
            }
            catch (Exception ex) { completed.TrySetResult(ex); }
        }) { IsBackground = true };
        thread.Start();

        try
        {
            Assert.That(await Task.WhenAny(completed.Task, Task.Delay(TimeSpan.FromSeconds(2))),
                Is.SameAs(completed.Task), "Server shutdown waited for the calling UI context.");
            Assert.That(await completed.Task, Is.Null);
        }
        finally
        {
            context.Resume();
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private sealed class PausedSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> pending = new();
        private bool resumed;

        public override void Post(SendOrPostCallback callback, object? state)
        {
            lock (pending)
            {
                if (!resumed)
                {
                    pending.Enqueue((callback, state));
                    return;
                }
            }
            ThreadPool.QueueUserWorkItem(_ => callback(state));
        }

        public void Resume()
        {
            lock (pending)
            {
                resumed = true;
                while (pending.TryDequeue(out var callback))
                    ThreadPool.QueueUserWorkItem(_ => callback.Callback(callback.State));
            }
        }
    }

    private static int AvailablePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static async Task<string> SendRawAsync(int port, string request)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        using var reader = new StreamReader(stream, Encoding.ASCII);
        return await reader.ReadToEndAsync();
    }
}
