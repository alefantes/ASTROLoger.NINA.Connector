using ASTROLoger.NINA.Connector.Settings;
using NINA.Core.Utility;
using NINA.Core.Enum;
using NINA.Equipment.Equipment;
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
using System.Windows;
using System.Windows.Threading;

namespace ASTROLoger.NINA.Connector.Events;

[Export(typeof(SessionStatusCollector))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class SessionStatusCollector : IAsyncDisposable
{
    private readonly ISequenceMediator sequences;
    private readonly IProfileService profiles;
    private readonly IWeatherDataMediator weather;
    private readonly ICameraMediator cameraMediator;
    private readonly IFilterWheelMediator filterWheelMediator;
    private readonly ITelescopeMediator telescopeMediator;
    private readonly IFocuserMediator focuserMediator;
    private readonly IRotatorMediator rotatorMediator;
    private readonly IGuiderMediator guiderMediator;
    private readonly IDomeMediator domeMediator;
    private readonly IFlatDeviceMediator flatDeviceMediator;
    private readonly ISwitchMediator switchMediator;
    private readonly ISafetyMonitorMediator safetyMonitorMediator;
    private readonly SnapshotStore store;
    private readonly PluginSettings settings;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private readonly object subscriptionGate = new();
    private PollingRun? activeRun;
    private bool initialized;
    private int enabled;
    private int disposed;
    private bool subscribed;

    [ImportingConstructor]
    public SessionStatusCollector(ISequenceMediator sequences, IProfileService profiles,
        IWeatherDataMediator weather, ICameraMediator cameraMediator,
        IFilterWheelMediator filterWheelMediator, ITelescopeMediator telescopeMediator,
        IFocuserMediator focuserMediator, IRotatorMediator rotatorMediator,
        IGuiderMediator guiderMediator, IDomeMediator domeMediator,
        IFlatDeviceMediator flatDeviceMediator, ISwitchMediator switchMediator,
        ISafetyMonitorMediator safetyMonitorMediator, SnapshotStore store, PluginSettings settings)
    {
        this.sequences = sequences;
        this.profiles = profiles;
        this.weather = weather;
        this.cameraMediator = cameraMediator;
        this.filterWheelMediator = filterWheelMediator;
        this.telescopeMediator = telescopeMediator;
        this.focuserMediator = focuserMediator;
        this.rotatorMediator = rotatorMediator;
        this.guiderMediator = guiderMediator;
        this.domeMediator = domeMediator;
        this.flatDeviceMediator = flatDeviceMediator;
        this.switchMediator = switchMediator;
        this.safetyMonitorMediator = safetyMonitorMediator;
        this.store = store;
        this.settings = settings;
    }

    public void Initialize()
    {
        if (initialized || Volatile.Read(ref disposed) != 0) return;
        initialized = true;
        settings.EnabledChanged += OnEnabledChanged;
        lifecycle.Wait();
        try
        {
            if (Volatile.Read(ref disposed) != 0)
            {
                settings.EnabledChanged -= OnEnabledChanged;
                return;
            }
            Volatile.Write(ref enabled, settings.Enabled ? 1 : 0);
            if (Volatile.Read(ref enabled) != 0) StartPolling();
            else store.ClearLiveSnapshots();
        }
        finally { lifecycle.Release(); }
    }

    private void StartPolling()
    {
        var run = new PollingRun();
        Volatile.Write(ref activeRun, run);
        run.Monitor = MonitorAsync(run);
    }

    private bool IsActive(PollingRun run) =>
        Volatile.Read(ref disposed) == 0 && ReferenceEquals(Volatile.Read(ref activeRun), run) &&
        !run.Token.IsCancellationRequested && Volatile.Read(ref enabled) != 0;

    private async void OnEnabledChanged(object? sender, EventArgs args)
    {
        Volatile.Write(ref enabled, settings.Enabled ? 1 : 0);
        store.ClearLiveSnapshots();
        if (Volatile.Read(ref disposed) != 0) return;

        try
        {
            await lifecycle.WaitAsync().ConfigureAwait(false);
            try
            {
                await StopPollingAsync().ConfigureAwait(false);
                if (Volatile.Read(ref disposed) == 0 && Volatile.Read(ref enabled) != 0) StartPolling();
            }
            finally { lifecycle.Release(); }
        }
        catch (Exception ex)
        {
            Logger.Error("ASTROLoger Connector could not switch session polling", ex);
        }
    }

    private async Task MonitorAsync(PollingRun run)
    {
        var token = run.Token;
        try
        {
            while (IsActive(run))
            {
                try
                {
                    if (Application.Current?.Dispatcher is { } dispatcher)
                    {
                        await dispatcher.InvokeAsync(() =>
                        {
                            if (!IsActive(run)) return;
                            PublishEquipment(run);
                            if (IsActive(run) && sequences.Initialized) PublishIfChanged(run);
                        }, DispatcherPriority.Normal, token).Task.ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Logger.Error("ASTROLoger Connector could not read sequence status", ex);
                }

                await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void PublishEquipment(PollingRun run)
    {
        var equipment = EquipmentCatalogReader.GetEquipmentVM();
        var snapshot = new EquipmentSnapshotPayload(
            EquipmentCatalogReader.ReadGroup(equipment, "CameraVM", ReadInfo("camera", cameraMediator.GetInfo)),
            EquipmentCatalogReader.ReadGroup(equipment, "TelescopeVM", ReadInfo("mount", telescopeMediator.GetInfo)),
            EquipmentCatalogReader.ReadGroup(equipment, "FocuserVM", ReadInfo("focuser", focuserMediator.GetInfo)),
            EquipmentCatalogReader.ReadGroup(equipment, "FilterWheelVM", ReadInfo("filter wheel", filterWheelMediator.GetInfo), ReadFilters()),
            EquipmentCatalogReader.ReadGroup(equipment, "RotatorVM", ReadInfo("rotator", rotatorMediator.GetInfo)),
            EquipmentCatalogReader.ReadGroup(equipment, "GuiderVM", ReadInfo("guider", guiderMediator.GetInfo)),
            EquipmentCatalogReader.ReadGroup(equipment, "DomeVM", ReadInfo("dome", domeMediator.GetInfo)),
            EquipmentCatalogReader.ReadGroup(equipment, "FlatDeviceVM", ReadInfo("flat device", flatDeviceMediator.GetInfo)),
            EquipmentCatalogReader.ReadGroup(equipment, "WeatherDataVM", ReadInfo("weather", weather.GetInfo)),
            EquipmentCatalogReader.ReadGroup(equipment, "SwitchVM", ReadInfo("switch", switchMediator.GetInfo)),
            EquipmentCatalogReader.ReadGroup(equipment, "SafetyMonitorVM", ReadInfo("safety monitor", safetyMonitorMediator.GetInfo)));
        if (IsActive(run)) store.UpdateEquipment(snapshot);
    }

    private static DeviceInfo? ReadInfo(string equipmentName, Func<DeviceInfo> readInfo)
    {
        try { return readInfo(); }
        catch (Exception ex)
        {
            Logger.Error($"ASTROLoger Connector could not read {equipmentName} status", ex);
            return null;
        }
    }

    private IReadOnlyList<FilterPayload>? ReadFilters()
    {
        try
        {
            var configuredFilters = profiles.ActiveProfile?.FilterWheelSettings?.FilterWheelFilters;
            return configuredFilters?
                .Where(filter => filter is not null && !string.IsNullOrWhiteSpace(filter.Name))
                .OrderBy(filter => filter.Position)
                .Select(filter => new FilterPayload(filter.Name, filter.Position))
                .ToArray() ?? Array.Empty<FilterPayload>();
        }
        catch (Exception ex)
        {
            Logger.Error("ASTROLoger Connector could not read configured filters", ex);
            return null;
        }
    }

    private void PublishIfChanged(PollingRun run)
    {
        lock (subscriptionGate)
        {
            if (!IsActive(run)) return;
            if (!subscribed)
            {
                sequences.SequenceStarting += OnSequenceStarting;
                sequences.SequenceFinished += OnSequenceFinished;
                subscribed = true;
            }
        }

        var simpleTargets = sequences.GetAllTargetsInSimpleSequence();
        var advancedTargets = sequences.GetAllTargetsInAdvancedSequence();
        var simpleIsRunning = run.SimpleRunning || simpleTargets.Any(target => target.Status == SequenceEntityStatus.RUNNING);
        var advancedRunning = sequences.IsAdvancedSequenceRunning();
        var snapshot = new SessionSnapshot(
            simpleTargets.Count,
            simpleIsRunning,
            advancedTargets.Count,
            advancedRunning,
            !string.IsNullOrWhiteSpace(sequences.GetAdvancedSequencerSavePath()));

        var now = DateTimeOffset.UtcNow;
        var sessions = new List<ObjectSessionPayload>(simpleTargets.Count + advancedTargets.Count);
        foreach (var target in simpleTargets) sessions.Add(ReadTarget(run, target, "simple", now));
        foreach (var target in advancedTargets) sessions.Add(ReadTarget(run, target, "advanced", now));
        var activeTargets = new HashSet<IDeepSkyObjectContainer>(simpleTargets, ReferenceEqualityComparer.Instance);
        activeTargets.UnionWith(advancedTargets);
        foreach (var target in run.Timings.Keys.Where(target => !activeTargets.Contains(target)).ToArray())
            run.Timings.Remove(target);

        var payload = snapshot.ToPayload(sessions);
        if (IsActive(run)) store.UpdateSession(payload);
    }

    private ObjectSessionPayload ReadTarget(PollingRun run, IDeepSkyObjectContainer target, string sequenceType, DateTimeOffset now)
    {
        if (!run.Timings.TryGetValue(target, out var timing))
            run.Timings[target] = timing = new TargetTiming();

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
        var cameraInfo = cameraMediator.GetInfo();
        int? defaultGain = cameraInfo.Connected && cameraInfo.CanSetGain && cameraInfo.DefaultGain >= 0
            ? cameraInfo.DefaultGain : null;
        var exposures = ReadExposures(target, defaultGain, Finite(camera.Temperature));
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
            CoordinateFormatter.RoundLatitude(site.Latitude),
            CoordinateFormatter.RoundLongitude(site.Longitude), Finite(site.Elevation),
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
            filter, exposure.Gain >= 0 ? exposure.Gain : defaultGain, temperature, exposure.ImageType);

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
        var run = Volatile.Read(ref activeRun);
        if (run is null || !IsActive(run)) return;

        try
        {
            if (Application.Current?.Dispatcher is not { } dispatcher) return;
            await dispatcher.InvokeAsync(() =>
            {
                if (!IsActive(run)) return;
                if (sender is ISimpleSequenceVM) run.SimpleRunning = running;
                PublishIfChanged(run);
            }, DispatcherPriority.Normal, run.Token).Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (run.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Logger.Error("ASTROLoger Connector could not update sequence status", ex);
        }
    }

    private async Task StopPollingAsync()
    {
        var run = Interlocked.Exchange(ref activeRun, null);
        if (run is null) return;

        try
        {
            await run.Cancellation.CancelAsync().ConfigureAwait(false);
            Unsubscribe();
            try { await run.Monitor.ConfigureAwait(false); }
            catch (OperationCanceledException) when (run.Token.IsCancellationRequested) { }
        }
        finally
        {
            Unsubscribe();
            store.ClearLiveSnapshots();
            run.Cancellation.Dispose();
        }
    }

    private void Unsubscribe()
    {
        lock (subscriptionGate)
        {
            if (!subscribed) return;
            sequences.SequenceStarting -= OnSequenceStarting;
            sequences.SequenceFinished -= OnSequenceFinished;
            subscribed = false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        Volatile.Write(ref enabled, 0);
        settings.EnabledChanged -= OnEnabledChanged;
        store.ClearLiveSnapshots();
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try { await StopPollingAsync().ConfigureAwait(false); }
        finally { lifecycle.Release(); }
    }

    private sealed class PollingRun
    {
        public CancellationTokenSource Cancellation { get; } = new();
        public CancellationToken Token { get; }
        public Task Monitor { get; set; } = Task.CompletedTask;
        public Dictionary<IDeepSkyObjectContainer, TargetTiming> Timings { get; } =
            new(ReferenceEqualityComparer.Instance);
        public bool SimpleRunning { get; set; }

        public PollingRun() => Token = Cancellation.Token;
    }
}
