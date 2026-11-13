using ASTROLoger.NINA.Connector.Settings;
using NINA.Core.Model;
using NINA.Image.ImageData;
using NINA.WPF.Base.Interfaces.Mediator;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;

namespace ASTROLoger.NINA.Connector.Events;

[Export(typeof(ImageEventCollector))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class ImageEventCollector : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IImageSaveMediator images;
    private readonly PluginSettings settings;
    private readonly HttpClient client = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly Channel<ConnectorEvent> queue = Channel.CreateBounded<ConnectorEvent>(
        new BoundedChannelOptions(512) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false });
    private CancellationTokenSource? shutdown;
    private Task? sender;
    private bool initialized;

    [ImportingConstructor]
    public ImageEventCollector(IImageSaveMediator images, PluginSettings settings)
    {
        this.images = images;
        this.settings = settings;
    }

    public void Initialize()
    {
        if (initialized) return;
        shutdown = new CancellationTokenSource();
        images.ImageSaved += OnImageSaved;
        images.ImageSaveFailed += OnImageSaveFailed;
        sender = SendLoopAsync(shutdown.Token);
        initialized = true;
    }

    private void OnImageSaved(object? sender, ImageSavedEventArgs args)
    {
        var metadata = args.MetaData;
        var exposureStarted = metadata?.Image?.ExposureStart;
        var payload = new SavedImagePayload(
            SafeFileName(args.PathToImage),
            EmptyToNull(metadata?.Target?.Name),
            EmptyToNull(metadata?.Camera?.Name),
            EmptyToNull(metadata?.Image?.ImageType),
            EmptyToNull(args.Filter ?? metadata?.FilterWheel?.Filter),
            FiniteOrNull(metadata?.Image?.ExposureTime),
            exposureStarted is { } start && start != DateTime.MinValue ? new DateTimeOffset(start.ToUniversalTime()) : null,
            metadata?.Image?.ExposureNumber >= 0 ? metadata.Image.ExposureNumber : null);

        Enqueue("image.saved", payload);
    }

    private Task OnImageSaveFailed(object? sender, ImageSaveFailedEventArgs args)
    {
        Enqueue("image.save_failed", new ImageFailurePayload(
            SafeFileName(args.FilePath),
            args.FailureStage.ToString(),
            args.IsDiskFull,
            args.Exception?.GetType().Name));
        return Task.CompletedTask;
    }

    private void Enqueue(string eventType, object payload)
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

    private static string? SafeFileName(Uri? path) =>
        path is null ? null : Path.GetFileName(Uri.UnescapeDataString(path.IsFile ? path.LocalPath : path.AbsolutePath));

    private static string? SafeFileName(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : Path.GetFileName(path);

    private static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static double? FiniteOrNull(double? value) => value.HasValue && double.IsFinite(value.Value) ? value : null;

    public async ValueTask DisposeAsync()
    {
        if (!initialized) return;
        images.ImageSaved -= OnImageSaved;
        images.ImageSaveFailed -= OnImageSaveFailed;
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
        }
        client.Dispose();
        initialized = false;
    }
}
