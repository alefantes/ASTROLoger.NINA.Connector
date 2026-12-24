using ASTROLoger.NINA.Connector.Settings;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace ASTROLoger.NINA.Connector.Events;

[Export(typeof(SnapshotServer))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class SnapshotServer : IAsyncDisposable
{
    private const string SessionPath = "/api/v1/session/current";
    private const string ImagePath = "/api/v1/image/latest";
    private const string EquipmentPath = "/api/v1/equipment/current";
    private const string EquipmentCatalogPath = "/api/v1/equipment";
    private const string FiltersPath = "/api/v1/equipment/filters";
    private const string CameraPath = "/api/v1/equipment/camera";
    private const string MountPath = "/api/v1/equipment/mount";
    private const string FocuserPath = "/api/v1/equipment/focuser";
    private readonly SnapshotStore store;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private PluginSettings? settings;
    private TcpListener? listener;
    private CancellationTokenSource? shutdown;
    private Task? server;

    [ImportingConstructor]
    public SnapshotServer(SnapshotStore store) => this.store = store;

    public int? BoundPort => listener is null ? null : ((IPEndPoint)listener.LocalEndpoint).Port;

    public void Initialize(PluginSettings settings)
    {
        if (this.settings is not null) return;
        this.settings = settings;
        settings.EnabledChanged += OnEnabledChanged;
        if (!settings.Enabled)
        {
            settings.SetServerInfo("Server is disabled.", "Enable the server to make snapshots available.");
            return;
        }
        StartConfigured(settings);
    }

    private void StartConfigured(PluginSettings settings)
    {
        if (!int.TryParse(settings.PreferredPort, out var preferredPort) || preferredPort is < 1 or > 65535)
        {
            settings.SetServerInfo("Server is not running.", "Enter a port from 1 to 65535, then toggle the server off and on.");
            return;
        }

        try
        {
            var actualPort = Start(preferredPort);
            settings.PreferredPort = actualPort.ToString();
            settings.SetServerInfo(
                BuildAddresses(actualPort, settings.AllowLanAccess),
                actualPort == preferredPort
                    ? $"Listening on port {actualPort}."
                    : $"Port {preferredPort} was occupied. Listening on free port {actualPort} instead.");
        }
        catch (SocketException ex)
        {
            Trace.TraceError("ASTROLoger Connector could not start its server: {0}", ex.SocketErrorCode);
            settings.SetServerInfo("Server is not running.", $"Could not bind a port: {ex.SocketErrorCode}.");
        }
    }

    private async void OnEnabledChanged(object? sender, EventArgs args)
    {
        try
        {
            await lifecycle.WaitAsync();
            try
            {
                await StopCoreAsync();
                if (settings is { } current)
                {
                    if (current.Enabled) StartConfigured(current);
                    else current.SetServerInfo("Server is disabled.", "Enable the server to make snapshots available.");
                }
            }
            finally
            {
                lifecycle.Release();
            }
        }
        catch (Exception ex)
        {
            Trace.TraceError("ASTROLoger Connector could not switch its server: {0}", ex.GetType().Name);
            settings?.SetServerInfo("Server is not running.", "Could not change the server state; try again.");
        }
    }

    public int Start(int preferredPort)
    {
        if (preferredPort is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(preferredPort));
        if (BoundPort is { } runningPort) return runningPort;

        // Start() both checks and reserves the port, avoiding a check/bind race.
        for (var offset = 0; offset <= 100 && preferredPort + offset <= 65535; offset++)
        {
            if (TryBind(preferredPort + offset, settings?.AllowLanAccess == true, out var bound)) return Run(bound);
        }

        // Let the operating system choose a free port if the nearby range is full.
        if (TryBind(0, settings?.AllowLanAccess == true, out var fallback)) return Run(fallback);
        throw new SocketException((int)SocketError.AddressAlreadyInUse);
    }

    private static bool TryBind(int port, bool allowLanAccess, out TcpListener bound)
    {
        bound = allowLanAccess && Socket.OSSupportsIPv6
            ? new TcpListener(IPAddress.IPv6Any, port)
            : new TcpListener(allowLanAccess ? IPAddress.Any : IPAddress.Loopback, port);
        if (allowLanAccess && Socket.OSSupportsIPv6) bound.Server.DualMode = true;
        bound.Server.ExclusiveAddressUse = true;
        try
        {
            bound.Start();
            return true;
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
        {
            bound.Stop();
            return false;
        }
    }

    private int Run(TcpListener bound)
    {
        listener = bound;
        shutdown = new CancellationTokenSource();
        server = ServeAsync(shutdown.Token);
        return ((IPEndPoint)bound.LocalEndpoint).Port;
    }

    public static string BuildAddresses(int port, bool allowLanAccess = false)
    {
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "localhost", "127.0.0.1" };
        try
        {
            if (allowLanAccess)
            {
                foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (network.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (var unicast in network.GetIPProperties().UnicastAddresses)
                    {
                        var address = unicast.Address;
                        if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
                            hosts.Add(address.ToString());
                    }
                }
            }
        }
        catch (NetworkInformationException) { }
        var orderedHosts = hosts.OrderBy(host => host == "localhost" ? 0 : host == "127.0.0.1" ? 1 : 2)
            .ThenBy(host => host)
            .ToArray();
        var endpoints = new[]
        {
            (Title: "Sessions", Path: SessionPath),
            (Title: "Equipment", Path: EquipmentCatalogPath),
            (Title: "Current equipment", Path: EquipmentPath),
        };
        return string.Join(Environment.NewLine + Environment.NewLine,
            endpoints.Select(endpoint => endpoint.Title + Environment.NewLine +
                string.Join(Environment.NewLine,
                    orderedHosts.Select(host => $"http://{host}:{port}{endpoint.Path}"))));
    }

    private async Task ServeAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                using var client = await listener!.AcceptTcpClientAsync(token);
                await HandleAsync(client, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (token.IsCancellationRequested) { }
        catch (SocketException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Trace.TraceError("ASTROLoger Connector server stopped: {0}", ex.GetType().Name);
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var requestLine = await reader.ReadLineAsync(timeout.Token);
            if (requestLine is null) return;
            for (var lineCount = 0; lineCount < 32; lineCount++)
            {
                var line = await reader.ReadLineAsync(timeout.Token);
                if (line is null) return;
                if (line.Length == 0) break;
                if (lineCount == 31) return;
            }

            var parts = requestLine.Split(' ', 3);
            var path = parts.Length == 3 && parts[0] == "GET" ? parts[1].Split('?', 2)[0] : "";
            object? payload = path switch
            {
                SessionPath => SessionPayloadForCurrentAccess(),
                ImagePath => store.CurrentImage,
                EquipmentPath => ConnectedEquipment(store.CurrentEquipment),
                EquipmentCatalogPath => store.CurrentEquipment,
                FiltersPath => store.CurrentEquipment?.FilterWheel,
                CameraPath => store.CurrentEquipment?.Camera,
                MountPath => store.CurrentEquipment?.Mount,
                FocuserPath => store.CurrentEquipment?.Focuser,
                _ => null,
            };
            var status = path != SessionPath && path != ImagePath && path != EquipmentPath && path != EquipmentCatalogPath && path != FiltersPath &&
                path != CameraPath && path != MountPath && path != FocuserPath ? "404 Not Found"
                : payload is null ? "503 Service Unavailable" : "200 OK";
            var body = payload is null ? "{\"detail\":\"snapshot_not_ready\"}" : JsonSerializer.Serialize(payload);
            var bodyBytes = Encoding.UTF8.GetBytes(body);
            var headers = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(headers, timeout.Token);
            await stream.WriteAsync(bodyBytes, timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        catch (IOException) { }
        catch (SocketException) { }
    }

    private SessionStatusPayload? SessionPayloadForCurrentAccess()
    {
        var payload = store.CurrentSession;
        if (payload is null || settings?.AllowLanAccess != true) return payload;

        return payload with
        {
            Sessions = payload.Sessions.Select(session => session with
            {
                LatitudeDegrees = null,
                LongitudeDegrees = null,
                ElevationM = null,
            }).ToArray(),
        };
    }

    private static IReadOnlyDictionary<string, EquipmentDevicePayload>? ConnectedEquipment(EquipmentSnapshotPayload? snapshot)
    {
        if (snapshot is null) return null;

        var connected = new Dictionary<string, EquipmentDevicePayload>();
        Add("camera", snapshot.Camera);
        Add("mount", snapshot.Mount);
        Add("focuser", snapshot.Focuser);
        Add("filter_wheel", snapshot.FilterWheel);
        Add("rotator", snapshot.Rotator);
        Add("guider", snapshot.Guider);
        Add("dome", snapshot.Dome);
        Add("flat_device", snapshot.FlatDevice);
        Add("weather", snapshot.Weather);
        Add("switch", snapshot.Switch);
        Add("safety_monitor", snapshot.SafetyMonitor);
        return connected.Count == 0 ? null : connected;

        void Add(string name, EquipmentDevicePayload group)
        {
            if (group.IsConnected != true) return;
            connected.Add(name, group with
            {
                Devices = group.Devices?.Where(device => device.IsConnected).ToArray(),
                SelectedDeviceId = string.Equals(group.SelectedDeviceId, group.ConnectedDeviceId,
                    StringComparison.Ordinal) ? group.SelectedDeviceId : null,
            });
        }
    }

    public async Task StopAsync()
    {
        await lifecycle.WaitAsync();
        try { await StopCoreAsync(); }
        finally { lifecycle.Release(); }
    }

    private async Task StopCoreAsync()
    {
        if (shutdown is null) return;
        await shutdown.CancelAsync();
        listener?.Stop();
        if (server is not null) await server;
        shutdown.Dispose();
        shutdown = null;
        listener = null;
        server = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (settings is { } current) current.EnabledChanged -= OnEnabledChanged;
        settings = null;
        await StopAsync();
    }
}
