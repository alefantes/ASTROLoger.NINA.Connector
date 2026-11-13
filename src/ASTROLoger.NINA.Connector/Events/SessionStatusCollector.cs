using ASTROLoger.NINA.Connector.Settings;
using NINA.Sequencer.Interfaces.Mediator;
using NINA.ViewModel.Interfaces;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.Windows;

namespace ASTROLoger.NINA.Connector.Events;

[Export(typeof(SessionStatusCollector))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class SessionStatusCollector : IAsyncDisposable
{
    private readonly ISequenceMediator sequences;
    private readonly PluginSettings settings;
    private readonly EventDeliveryService delivery;
    private CancellationTokenSource? shutdown;
    private Task? monitor;
    private bool subscribed;
    private bool simpleRunning;
    private SessionSnapshot? lastPublished;
    private DateTimeOffset lastPublishedAt;

    [ImportingConstructor]
    public SessionStatusCollector(ISequenceMediator sequences, PluginSettings settings, EventDeliveryService delivery)
    {
        this.sequences = sequences;
        this.settings = settings;
        this.delivery = delivery;
    }

    public void Initialize()
    {
        if (shutdown is not null) return;
        shutdown = new CancellationTokenSource();
        monitor = MonitorAsync(shutdown.Token);
    }

    private async Task MonitorAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (sequences.Initialized && Application.Current?.Dispatcher is { } dispatcher)
                    {
                        await dispatcher.InvokeAsync(PublishIfChanged).Task;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Trace.TraceError("ASTROLoger Connector could not read sequence status: {0}", ex.GetType().Name);
                }

                await Task.Delay(TimeSpan.FromSeconds(2), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void PublishIfChanged()
    {
        if (!subscribed)
        {
            sequences.SequenceStarting += OnSequenceStarting;
            sequences.SequenceFinished += OnSequenceFinished;
            subscribed = true;
        }

        if (!settings.Enabled)
        {
            lastPublished = null;
            return;
        }

        var snapshot = new SessionSnapshot(
            sequences.GetAllTargetsInSimpleSequence().Count,
            simpleRunning,
            sequences.GetAllTargetsInAdvancedSequence().Count,
            sequences.IsAdvancedSequenceRunning(),
            !string.IsNullOrWhiteSpace(sequences.GetAdvancedSequencerSavePath()));

        var now = DateTimeOffset.UtcNow;
        if (snapshot == lastPublished && now - lastPublishedAt < TimeSpan.FromMinutes(1)) return;

        delivery.Enqueue("session.status", snapshot.ToPayload());
        lastPublished = snapshot;
        lastPublishedAt = now;
    }

    private Task OnSequenceStarting(object sender, EventArgs args) => OnSequenceStateChanged(sender, true);

    private Task OnSequenceFinished(object sender, EventArgs args) => OnSequenceStateChanged(sender, false);

    private async Task OnSequenceStateChanged(object sender, bool running)
    {
        try
        {
            if (Application.Current?.Dispatcher is not { } dispatcher) return;
            await dispatcher.InvokeAsync(() =>
            {
                if (sender is ISimpleSequenceVM) simpleRunning = running;
                PublishIfChanged();
            }).Task;
        }
        catch (Exception ex)
        {
            Trace.TraceError("ASTROLoger Connector could not update sequence status: {0}", ex.GetType().Name);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (shutdown is null) return;
        await shutdown.CancelAsync();
        if (monitor is not null)
        {
            try { await monitor; }
            catch (OperationCanceledException) { }
        }
        if (subscribed)
        {
            sequences.SequenceStarting -= OnSequenceStarting;
            sequences.SequenceFinished -= OnSequenceFinished;
            subscribed = false;
        }
        shutdown.Dispose();
        shutdown = null;
    }
}
