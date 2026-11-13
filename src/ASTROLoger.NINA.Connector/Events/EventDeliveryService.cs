using ASTROLoger.NINA.Connector.Settings;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;

namespace ASTROLoger.NINA.Connector.Events;

[Export(typeof(EventDeliveryService))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class EventDeliveryService : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly PluginSettings settings;
    private readonly HttpClient client = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly Channel<ConnectorEvent> queue = Channel.CreateBounded<ConnectorEvent>(
        new BoundedChannelOptions(512) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false });
    private CancellationTokenSource? shutdown;
    private Task? sender;

    [ImportingConstructor]
    public EventDeliveryService(PluginSettings settings) => this.settings = settings;

    public void Initialize()
    {
        if (shutdown is not null) return;
        shutdown = new CancellationTokenSource();
        sender = SendLoopAsync(shutdown.Token);
    }

    public void Enqueue(string eventType, object payload)
    {
        if (!settings.Enabled) return;
        var item = new ConnectorEvent(Guid.NewGuid(), eventType, DateTimeOffset.UtcNow, "N.I.N.A.", payload);
        if (!queue.Writer.TryWrite(item))
        {
            Trace.TraceError("ASTROLoger Connector event queue is full; event {0} was dropped.", item.EventId);
        }
    }

    private async Task SendLoopAsync(CancellationToken token)
    {
        try
        {
            await foreach (var item in queue.Reader.ReadAllAsync(token))
            {
                var endpoint = EventEndpoint.TryCreate(settings.BaseUrl, settings.EventPath);
                if (endpoint is null)
                {
                    Trace.TraceError("ASTROLoger Connector has an invalid FastAPI URL or event path.");
                    continue;
                }

                for (var attempt = 0; attempt < 6; attempt++)
                {
                    try
                    {
                        using var response = await client.PostAsJsonAsync(endpoint, item, JsonOptions, token);
                        if (response.IsSuccessStatusCode) break;
                        if (IsPermanentClientError(response.StatusCode))
                        {
                            Trace.TraceError("ASTROLoger Connector endpoint rejected event {0} with HTTP {1}.", item.EventId, (int)response.StatusCode);
                            break;
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Trace.TraceError("ASTROLoger Connector could not send event {0}: {1}", item.EventId, ex.GetType().Name);
                    }

                    if (attempt < 5)
                    {
                        var delaySeconds = Math.Min(30, 1 << attempt);
                        await Task.Delay(TimeSpan.FromSeconds(delaySeconds), token);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private static bool IsPermanentClientError(HttpStatusCode status) =>
        (int)status is >= 400 and < 500 && status != HttpStatusCode.RequestTimeout && (int)status != 429;

    public async ValueTask DisposeAsync()
    {
        queue.Writer.TryComplete();
        if (shutdown is not null)
        {
            await shutdown.CancelAsync();
            if (sender is not null)
            {
                try { await sender; }
                catch (OperationCanceledException) { }
            }
            shutdown.Dispose();
            shutdown = null;
        }
        client.Dispose();
    }
}
