using ASTROLoger.NINA.Connector.Settings;
using NINA.Core.Utility;
using System.ComponentModel.Composition;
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
    private const int DefaultMaxConcurrentClients = PluginSettings.DefaultClientLimit;
    private const int MaxAllowedConcurrentClients = PluginSettings.MaximumClientLimit;
    private const int MaxRequestLineBytes = 8192;
    private const int MaxHeaderBytes = 16384;
    private const int MaxHeaderLines = 32;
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
    private int disposed;

    [ImportingConstructor]
    public SnapshotServer(SnapshotStore store) => this.store = store;

    public int? BoundPort => listener is null ? null : ((IPEndPoint)listener.LocalEndpoint).Port;

    public async Task InitializeAsync(PluginSettings settings)
    {
        await lifecycle.WaitAsync();
        try
        {
            if (Volatile.Read(ref disposed) != 0 || this.settings is not null) return;
            this.settings = settings;
            settings.EnabledChanged += OnEnabledChanged;
            if (settings.Enabled) StartConfigured(settings);
            else settings.SetServerInfo("Server is disabled.", "Enable the server to make snapshots available.");
        }
        finally { lifecycle.Release(); }
    }

    private void StartConfigured(PluginSettings settings, SynchronizationContext? updateContext = null)
    {
        if (!int.TryParse(settings.PreferredPort, out var preferredPort) || preferredPort is < 1 or > 65535)
        {
            UpdateSettings(updateContext, () => settings.SetServerInfo("Server is not running.",
                "Enter a port from 1 to 65535, then toggle the server off and on."));
            return;
        }
        var maxConcurrentClients = settings.MaxConcurrentClients;

        try
        {
            var actualPort = StartCore(preferredPort, maxConcurrentClients);
            var addresses = BuildAddresses(actualPort, settings.AllowLanAccess);
            UpdateSettings(updateContext, () =>
            {
                settings.PreferredPort = actualPort.ToString();
                settings.SetServerInfo(addresses,
                    actualPort == preferredPort
                        ? $"Listening on port {actualPort}."
                        : $"Port {preferredPort} was occupied. Listening on free port {actualPort} instead.");
            });
        }
        catch (SocketException ex)
        {
            Logger.Error("ASTROLoger Connector could not start its server", ex);
            UpdateSettings(updateContext, () => settings.SetServerInfo("Server is not running.",
                $"Could not bind a port: {ex.SocketErrorCode}."));
        }
    }

    private void UpdateSettings(SynchronizationContext? context, Action update)
    {
        void Apply()
        {
            if (Volatile.Read(ref disposed) == 0) update();
        }

        if (context is null || ReferenceEquals(SynchronizationContext.Current, context)) Apply();
        else context.Post(_ => Apply(), null);
    }

    private async void OnEnabledChanged(object? sender, EventArgs args)
    {
        var updateContext = SynchronizationContext.Current;
        try
        {
            await lifecycle.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref disposed) != 0) return;
                await StopCoreAsync().ConfigureAwait(false);
                if (Volatile.Read(ref disposed) == 0 && settings is { } current)
                {
                    if (current.Enabled) StartConfigured(current, updateContext);
                    else UpdateSettings(updateContext, () => current.SetServerInfo("Server is disabled.",
                        "Enable the server to make snapshots available."));
                }
            }
            finally
            {
                lifecycle.Release();
            }
        }
        catch (Exception ex)
        {
            Logger.Error("ASTROLoger Connector could not switch its server", ex);
            if (Volatile.Read(ref disposed) == 0)
                UpdateSettings(updateContext, () => settings?.SetServerInfo("Server is not running.",
                    "Could not change the server state; try again."));
        }
    }

    public async Task<int> StartAsync(int preferredPort, int maxConcurrentClients = DefaultMaxConcurrentClients)
    {
        await lifecycle.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            return StartCore(preferredPort, maxConcurrentClients);
        }
        finally { lifecycle.Release(); }
    }

    private int StartCore(int preferredPort, int maxConcurrentClients)
    {
        if (preferredPort is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(preferredPort));
        if (maxConcurrentClients is < 1 or > MaxAllowedConcurrentClients)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentClients));
        if (BoundPort is { } runningPort) return runningPort;

        // Start() both checks and reserves the port, avoiding a check/bind race.
        for (var offset = 0; offset <= 100 && preferredPort + offset <= 65535; offset++)
        {
            if (TryBind(preferredPort + offset, settings?.AllowLanAccess == true, out var bound))
                return Run(bound, maxConcurrentClients);
        }

        // Let the operating system choose a free port if the nearby range is full.
        if (TryBind(0, settings?.AllowLanAccess == true, out var fallback))
            return Run(fallback, maxConcurrentClients);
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

    private int Run(TcpListener bound, int maxConcurrentClients)
    {
        listener = bound;
        shutdown = new CancellationTokenSource();
        server = ServeAsync(shutdown.Token, maxConcurrentClients);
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

    private async Task ServeAsync(CancellationToken token, int maxConcurrentClients)
    {
        var capacity = new SemaphoreSlim(maxConcurrentClients, maxConcurrentClients);
        var handlers = new HashSet<Task>();
        try
        {
            while (!token.IsCancellationRequested)
            {
                await capacity.WaitAsync(token).ConfigureAwait(false);
                TcpClient client;
                try
                {
                    client = await listener!.AcceptTcpClientAsync(token).ConfigureAwait(false);
                }
                catch (Exception ex) when (token.IsCancellationRequested &&
                    ex is OperationCanceledException or ObjectDisposedException or SocketException)
                {
                    capacity.Release();
                    break;
                }
                catch (ObjectDisposedException ex)
                {
                    capacity.Release();
                    Logger.Error("ASTROLoger Connector listener was disposed unexpectedly", ex);
                    break;
                }
                catch (Exception ex)
                {
                    capacity.Release();
                    Logger.Error("ASTROLoger Connector could not accept a client", ex);
                    await Task.Delay(100, token).ConfigureAwait(false);
                    continue;
                }

                var handler = HandleClientAsync(client, capacity, token);
                lock (handlers) handlers.Add(handler);
                _ = handler.ContinueWith(completed =>
                {
                    lock (handlers) handlers.Remove(completed);
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Logger.Error("ASTROLoger Connector server stopped", ex);
        }
        finally
        {
            try
            {
                Task[] remaining;
                lock (handlers) remaining = handlers.ToArray();
                await Task.WhenAll(remaining).ConfigureAwait(false);
            }
            finally { capacity.Dispose(); }
        }
    }

    private async Task HandleClientAsync(TcpClient client, SemaphoreSlim capacity, CancellationToken token)
    {
        using (client)
        {
            try { await HandleAsync(client, token); }
            catch (Exception ex) when (token.IsCancellationRequested && ex is OperationCanceledException or IOException or SocketException) { }
            catch (Exception ex) { Logger.Error("ASTROLoger Connector could not process a client", ex); }
            finally { capacity.Release(); }
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var stream = client.GetStream();
            using var reader = new BufferedStream(stream, 1024);
            var lineBuffer = new byte[MaxHeaderBytes];
            var singleByte = new byte[1];
            string? requestLine;
            try { (requestLine, _) = await ReadLineAsync(reader, lineBuffer, singleByte, MaxRequestLineBytes, timeout.Token); }
            catch (RequestTooLargeException)
            {
                await WriteResponseAsync(stream, "414 URI Too Long", "{\"detail\":\"request_line_too_long\"}", timeout.Token);
                return;
            }
            if (requestLine is null) return;

            var remainingHeaderBytes = MaxHeaderBytes;
            var completeHeaders = false;
            for (var lineCount = 0; lineCount < MaxHeaderLines; lineCount++)
            {
                string? line;
                int bytesRead;
                try
                {
                    (line, bytesRead) = await ReadLineAsync(reader, lineBuffer, singleByte,
                        remainingHeaderBytes, timeout.Token);
                }
                catch (RequestTooLargeException)
                {
                    await WriteResponseAsync(stream, "431 Request Header Fields Too Large",
                        "{\"detail\":\"headers_too_large\"}", timeout.Token);
                    return;
                }
                if (line is null) return;
                remainingHeaderBytes -= bytesRead;
                if (remainingHeaderBytes < 0) break;
                if (line.Length == 0)
                {
                    completeHeaders = true;
                    break;
                }
            }
            if (!completeHeaders)
            {
                await WriteResponseAsync(stream, "431 Request Header Fields Too Large",
                    "{\"detail\":\"headers_too_large\"}", timeout.Token);
                return;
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
            await WriteResponseAsync(stream, status, body, timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        catch (IOException) { }
        catch (SocketException) { }
    }

    private static async Task<(string? Line, int BytesRead)> ReadLineAsync(BufferedStream stream,
        byte[] lineBuffer, byte[] singleByte, int maxBytes, CancellationToken token)
    {
        var count = 0;
        while (true)
        {
            if (await stream.ReadAsync(singleByte.AsMemory(), token) == 0) return (null, count);
            if (singleByte[0] == (byte)'\n')
            {
                var length = count > 0 && lineBuffer[count - 1] == (byte)'\r' ? count - 1 : count;
                return (Encoding.ASCII.GetString(lineBuffer, 0, length), count + 1);
            }
            if (count >= maxBytes) throw new RequestTooLargeException();
            lineBuffer[count++] = singleByte[0];
        }
    }

    private static async Task WriteResponseAsync(Stream stream, string status, string body, CancellationToken token)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var headers = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(headers, token);
        await stream.WriteAsync(bodyBytes, token);
    }

    private sealed class RequestTooLargeException : Exception;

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
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try { await StopCoreAsync().ConfigureAwait(false); }
        finally { lifecycle.Release(); }
    }

    private async Task StopCoreAsync()
    {
        if (shutdown is null) return;
        await shutdown.CancelAsync().ConfigureAwait(false);
        listener?.Stop();
        try { if (server is not null) await server.ConfigureAwait(false); }
        finally
        {
            shutdown.Dispose();
            shutdown = null;
            listener = null;
            server = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        if (settings is { } current) current.EnabledChanged -= OnEnabledChanged;
        await StopAsync().ConfigureAwait(false);
        settings = null;
    }
}
