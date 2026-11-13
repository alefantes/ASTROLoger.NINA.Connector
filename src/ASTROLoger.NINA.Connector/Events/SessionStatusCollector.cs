using ASTROLoger.NINA.Connector.Settings;
using NINA.Core.Enum;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Profile.Interfaces;
using NINA.Sequencer;
using NINA.Sequencer.Conditions;
using NINA.Sequencer.Container;
using NINA.Sequencer.Interfaces.Mediator;
using NINA.Sequencer.SequenceItem;
using NINA.Sequencer.SequenceItem.FilterWheel;
using NINA.Sequencer.SequenceItem.Imaging;
using NINA.ViewModel.Interfaces;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;

namespace ASTROLoger.NINA.Connector.Events;

[Export(typeof(SessionStatusCollector))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class SessionStatusCollector : IAsyncDisposable
{
    private readonly ISequenceMediator sequences;
    private readonly IProfileService profiles;
    private readonly IWeatherDataMediator weather;
    private readonly PluginSettings settings;
    private readonly EventDeliveryService delivery;
    private readonly Dictionary<IDeepSkyObjectContainer, TargetTiming> timings =
        new(ReferenceEqualityComparer.Instance);
    private CancellationTokenSource? shutdown;
    private Task? monitor;
    private bool subscribed;
    private bool simpleRunning;
    private string? lastPublishedJson;
    private DateTimeOffset lastPublishedAt;

    [ImportingConstructor]
    public SessionStatusCollector(ISequenceMediator sequences, IProfileService profiles,
        IWeatherDataMediator weather, PluginSettings settings, EventDeliveryService delivery)
    {
        this.sequences = sequences;
        this.profiles = profiles;
        this.weather = weather;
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
            lastPublishedJson = null;
            return;
        }

        var simpleTargets = sequences.GetAllTargetsInSimpleSequence();
        var advancedTargets = sequences.GetAllTargetsInAdvancedSequence();
        var simpleIsRunning = simpleRunning || simpleTargets.Any(target => target.Status == SequenceEntityStatus.RUNNING);
        var advancedRunning = sequences.IsAdvancedSequenceRunning();
        var snapshot = new SessionSnapshot(
            simpleTargets.Count,
            simpleIsRunning,
            advancedTargets.Count,
            advancedRunning,
            !string.IsNullOrWhiteSpace(sequences.GetAdvancedSequencerSavePath()));

        var now = DateTimeOffset.UtcNow;
        var sessions = new List<ObjectSessionPayload>(simpleTargets.Count + advancedTargets.Count);
        foreach (var target in simpleTargets) sessions.Add(ReadTarget(target, "simple", now));
        foreach (var target in advancedTargets) sessions.Add(ReadTarget(target, "advanced", now));
        var activeTargets = new HashSet<IDeepSkyObjectContainer>(simpleTargets, ReferenceEqualityComparer.Instance);
        activeTargets.UnionWith(advancedTargets);
        foreach (var target in timings.Keys.Where(target => !activeTargets.Contains(target)).ToArray())
            timings.Remove(target);

        var payload = snapshot.ToPayload(sessions);
        var json = JsonSerializer.Serialize(payload);
        if (json == lastPublishedJson && now - lastPublishedAt < TimeSpan.FromMinutes(1)) return;

        delivery.Enqueue("session.status", payload);
        lastPublishedJson = json;
        lastPublishedAt = now;
    }

    private ObjectSessionPayload ReadTarget(IDeepSkyObjectContainer target, string sequenceType, DateTimeOffset now)
    {
        if (!timings.TryGetValue(target, out var timing))
            timings[target] = timing = new TargetTiming();

        var running = target.Status == SequenceEntityStatus.RUNNING;
        if (running && !timing.WasRunning)
        {
            timing.StartedAtUtc = now;
            timing.EndedAtUtc = null;
        }
        else if (!running && timing.WasRunning)
            timing.EndedAtUtc = now;
        timing.WasRunning = running;

        var name = target.Target?.TargetName;
        if (string.IsNullOrWhiteSpace(name)) name = null;
        var coordinates = target.Target?.InputCoordinates?.Coordinates;
        var site = profiles.ActiveProfile.AstrometrySettings;
        var camera = profiles.ActiveProfile.CameraSettings;
        var weatherInfo = weather.GetInfo();
        var exposures = ReadExposures(target, camera.Gain, Finite(camera.Temperature));
        int? plannedFrames = 0;
        var capturedFrames = 0;
        foreach (var exposure in exposures)
        {
            plannedFrames = Add(plannedFrames, exposure.PlannedCount);
            capturedFrames = Add(capturedFrames, exposure.CapturedCount) ?? int.MaxValue;
        }

        return new ObjectSessionPayload(
            sequenceType, running, name, name,
            Finite(coordinates?.RA), Finite(coordinates?.Dec),
            Finite(site.Latitude), Finite(site.Longitude), Finite(site.Elevation),
            weatherInfo?.Connected == true ? Finite(weatherInfo.Temperature) : null,
            weatherInfo?.Connected == true ? Finite(weatherInfo.Humidity) : null,
            null, exposures, plannedFrames, capturedFrames,
            timing.StartedAtUtc, timing.EndedAtUtc);
    }

    private static List<ExposurePayload> ReadExposures(IDeepSkyObjectContainer target,
        int? defaultGain, double? temperature)
    {
        var result = new List<ExposurePayload>();
        string? filter = null;
        var multiplier = target is IConditionable conditionable
            ? ApplyConditions(1, conditionable)
            : 1;
        ReadItems(target.Items, multiplier, defaultGain, temperature, ref filter, result);
        return result;
    }

    private static void ReadItems(IEnumerable<ISequenceItem> items, int? multiplier,
        int? defaultGain, double? temperature, ref string? filter, List<ExposurePayload> result)
    {
        foreach (var item in items)
        {
            if (item.Status == SequenceEntityStatus.DISABLED) continue;
            if (item is SwitchFilter switchFilter)
            {
                filter = switchFilter.Filter?.Name;
                continue;
            }

            if (item is SmartExposure smart)
            {
                var count = smart.GetLoopCondition()?.Iterations;
                result.Add(ToExposure(smart.GetTakeExposure(), Multiply(multiplier, count),
                    smart.GetSwitchFilter()?.Filter?.Name, defaultGain, temperature));
                continue;
            }

            if (item is TakeExposure takeExposure)
            {
                result.Add(ToExposure(takeExposure, multiplier, filter, defaultGain, temperature));
                continue;
            }

            if (item is ISequenceContainer container)
            {
                // SimpleExposure lives in NINA.exe, outside the public NuGet assemblies.
                if (item.GetType().Name == "SimpleExposure" &&
                    item.GetType().GetProperty("Enabled")?.GetValue(item) is false) continue;
                var count = container is IConditionable conditionable
                    ? ApplyConditions(multiplier, conditionable)
                    : multiplier;
                ReadItems(container.Items, count, defaultGain, temperature, ref filter, result);
            }
        }
    }

    private static int? ApplyConditions(int? multiplier, IConditionable conditionable)
    {
        foreach (var condition in conditionable.Conditions)
            multiplier = condition is LoopCondition loop
                ? Multiply(multiplier, loop.Iterations)
                : null;
        return multiplier;
    }

    private static ExposurePayload ToExposure(TakeExposure exposure, int? count,
        string? filter, int? defaultGain, double? temperature) =>
        new(count, Math.Max(0, exposure.ExposureCount), Finite(exposure.ExposureTime),
            filter, exposure.Gain >= 0 ? exposure.Gain : defaultGain, temperature);

    private static double? Finite(double? value) =>
        value is { } number && double.IsFinite(number) ? number : null;

    private static int? Add(int? left, int? right) =>
        left is { } a && right is { } b && (long)a + b <= int.MaxValue ? a + b : null;

    private static int? Multiply(int? left, int? right) =>
        left is { } a && right is { } b && b >= 0 && (long)a * b <= int.MaxValue ? a * b : null;

    private sealed class TargetTiming
    {
        public DateTimeOffset? StartedAtUtc { get; set; }
        public DateTimeOffset? EndedAtUtc { get; set; }
        public bool WasRunning { get; set; }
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
