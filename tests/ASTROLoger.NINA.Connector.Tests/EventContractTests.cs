using ASTROLoger.NINA.Connector.Events;
using NINA.Equipment.Equipment;
using NINA.Equipment.Interfaces;
using NINA.Equipment.Interfaces.ViewModel;
using NUnit.Framework;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;

namespace ASTROLoger.NINA.Connector.Tests;

[TestFixture]
public sealed class EventContractTests
{
    [Test]
    public void ConnectorShowsLocalhostAndIpAddresses()
    {
        var addresses = SnapshotServer.BuildAddresses(1889);
        Assert.That(addresses, Does.Contain("http://localhost:1889/api/v1/session/current"));
        Assert.That(addresses, Does.Contain("http://127.0.0.1:1889/api/v1/session/current"));
        Assert.That(addresses, Does.Contain("http://localhost:1889/api/v1/equipment" + Environment.NewLine));
        Assert.That(addresses, Does.Contain("http://127.0.0.1:1889/api/v1/equipment" + Environment.NewLine));
        Assert.That(addresses, Does.Contain("http://localhost:1889/api/v1/equipment/current"));
        Assert.That(addresses, Does.Contain("http://127.0.0.1:1889/api/v1/equipment/current"));
        Assert.That(addresses, Does.Contain("Sessions"));
        Assert.That(addresses, Does.Contain("Equipment"));
        Assert.That(addresses, Does.Contain("Current equipment"));
    }

    [Test]
    public async Task BusyPortIsSkippedAndActualPortServesSnapshots()
    {
        using var occupied = new TcpListener(IPAddress.Any, 0);
        occupied.Server.ExclusiveAddressUse = true;
        occupied.Start();
        var busyPort = ((IPEndPoint)occupied.LocalEndpoint).Port;
        var store = new SnapshotStore();
        await using var server = new SnapshotServer(store);
        var activePort = await server.StartAsync(busyPort);
        Assert.That(activePort, Is.Not.EqualTo(busyPort));
        Assert.That(server.BoundPort, Is.EqualTo(activePort));

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var url = $"http://127.0.0.1:{activePort}/api/v1/session/current";
        Assert.That((int)(await client.GetAsync(url)).StatusCode, Is.EqualTo(503));

        store.UpdateSession(new SessionSnapshot(0, false, 0, false, false).ToPayload());
        using var response = await client.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((int)(await client.GetAsync($"http://localhost:{activePort}/api/v1/session/current")).StatusCode,
            Is.EqualTo(200));
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(json.RootElement.GetProperty("has_session").GetBoolean(), Is.False);
        var imageUrl = $"http://127.0.0.1:{activePort}/api/v1/image/latest";
        Assert.That((int)(await client.GetAsync(imageUrl)).StatusCode, Is.EqualTo(503));
        store.UpdateImage(new SavedImagePayload("frame.fits", "M31", "Camera", "LIGHT", "L", 60, null, 1));
        using var imageResponse = await client.GetAsync(imageUrl);
        Assert.That(imageResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var imageJson = JsonDocument.Parse(await imageResponse.Content.ReadAsStringAsync());
        Assert.That(imageJson.RootElement.GetProperty("file_name").GetString(), Is.EqualTo("frame.fits"));
        Assert.That((int)(await client.GetAsync($"http://127.0.0.1:{activePort}/wrong")).StatusCode,
            Is.EqualTo(404));

        store.ClearLiveSnapshots();
        Assert.That((int)(await client.GetAsync(url)).StatusCode, Is.EqualTo(503));
        Assert.That((int)(await client.GetAsync(imageUrl)).StatusCode, Is.EqualTo(200));
        store.UpdateSession(new SessionSnapshot(0, false, 0, false, false).ToPayload());

        await server.StopAsync();
        Assert.That(server.BoundPort, Is.Null);
        using (var probe = new TcpListener(IPAddress.Any, activePort))
        {
            probe.Server.ExclusiveAddressUse = true;
            probe.Start();
        }
        Assert.That(await server.StartAsync(activePort), Is.EqualTo(activePort));
        Assert.That((int)(await client.GetAsync(url)).StatusCode, Is.EqualTo(200));
    }

    [Test]
    public async Task EquipmentEndpointServesCurrentDeviceSnapshot()
    {
        using var portReservation = new TcpListener(IPAddress.Loopback, 0);
        portReservation.Start();
        var port = ((IPEndPoint)portReservation.LocalEndpoint).Port;
        portReservation.Stop();

        var store = new SnapshotStore();
        await using var server = new SnapshotServer(store);
        var activePort = await server.StartAsync(port);
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var url = $"http://127.0.0.1:{activePort}/api/v1/equipment/current";

        using var unavailable = await client.GetAsync(url);
        Assert.That(unavailable.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That((int)(await client.GetAsync($"http://127.0.0.1:{activePort}/api/v1/equipment")).StatusCode,
            Is.EqualTo(503));
        using var unavailableJson = JsonDocument.Parse(await unavailable.Content.ReadAsStringAsync());
        Assert.That(unavailableJson.RootElement.GetProperty("detail").GetString(), Is.EqualTo("snapshot_not_ready"));

        store.UpdateEquipment(new EquipmentSnapshotPayload(
            new EquipmentDevicePayload(true, null,
                [new EquipmentCatalogDevicePayload("cam-1", "Camera One", "Camera One", "ASCOM", true, false, true),
                 new EquipmentCatalogDevicePayload("cam-2", "Camera Two", "Camera Two", "ASCOM", true, true, false)],
                "cam-2", "cam-1"),
            new EquipmentDevicePayload(false, null,
                [new EquipmentCatalogDevicePayload("mount-1", "Mount", "Mount", "ASCOM", true, true, false)],
                "mount-1"),
            new EquipmentDevicePayload(null),
            new EquipmentDevicePayload(true, [new FilterPayload("L", 0)]),
            new EquipmentDevicePayload(false),
            new EquipmentDevicePayload(false),
            new EquipmentDevicePayload(false),
            new EquipmentDevicePayload(false),
            new EquipmentDevicePayload(false),
            new EquipmentDevicePayload(false),
            new EquipmentDevicePayload(false)));

        using var response = await client.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var equipment = json.RootElement;
        Assert.That(equipment.GetProperty("camera").GetProperty("is_connected").GetBoolean(), Is.True);
        var cameras = equipment.GetProperty("camera").GetProperty("devices");
        Assert.That(cameras.GetArrayLength(), Is.EqualTo(1));
        Assert.That(cameras[0].GetProperty("id").GetString(), Is.EqualTo("cam-1"));
        Assert.That(cameras[0].GetProperty("is_connected").GetBoolean(), Is.True);
        Assert.That(equipment.GetProperty("camera").GetProperty("selected_device_id").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(equipment.TryGetProperty("mount", out _), Is.False);
        Assert.That(equipment.TryGetProperty("focuser", out _), Is.False);
        var wheel = equipment.GetProperty("filter_wheel");
        Assert.That(wheel.GetProperty("is_connected").GetBoolean(), Is.True);
        Assert.That(wheel.GetProperty("filters")[0].GetProperty("name").GetString(), Is.EqualTo("L"));
        Assert.That(wheel.GetProperty("filters")[0].GetProperty("position").GetInt32(), Is.Zero);
        foreach (var group in new[] { "rotator", "guider", "dome", "flat_device", "weather", "switch", "safety_monitor" })
            Assert.That(equipment.TryGetProperty(group, out _), Is.False);

        using var catalogResponse = await client.GetAsync($"http://127.0.0.1:{activePort}/api/v1/equipment");
        Assert.That(catalogResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var catalogJson = JsonDocument.Parse(await catalogResponse.Content.ReadAsStringAsync());
        Assert.That(catalogJson.RootElement.GetProperty("camera").GetProperty("devices").GetArrayLength(), Is.EqualTo(2));
        Assert.That(catalogJson.RootElement.GetProperty("camera").GetProperty("selected_device_id").GetString(), Is.EqualTo("cam-2"));
        Assert.That(catalogJson.RootElement.GetProperty("mount").GetProperty("devices").GetArrayLength(), Is.EqualTo(1));

        store.ClearLiveSnapshots();
        Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That((await client.GetAsync($"http://127.0.0.1:{activePort}/api/v1/equipment")).StatusCode,
            Is.EqualTo(HttpStatusCode.ServiceUnavailable));

        store.UpdateEquipment(new EquipmentSnapshotPayload(
            new EquipmentDevicePayload(false), new EquipmentDevicePayload(false), new EquipmentDevicePayload(null),
            new EquipmentDevicePayload(false), new EquipmentDevicePayload(false), new EquipmentDevicePayload(false),
            new EquipmentDevicePayload(false), new EquipmentDevicePayload(false), new EquipmentDevicePayload(false),
            new EquipmentDevicePayload(false), new EquipmentDevicePayload(false)));
        using var disconnected = await client.GetAsync(url);
        Assert.That(disconnected.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        using var disconnectedJson = JsonDocument.Parse(await disconnected.Content.ReadAsStringAsync());
        Assert.That(disconnectedJson.RootElement.GetProperty("detail").GetString(), Is.EqualTo("snapshot_not_ready"));
        Assert.That((await client.GetAsync($"http://127.0.0.1:{activePort}/api/v1/equipment")).StatusCode,
            Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public void EquipmentCatalogIncludesSavedOfflineDeviceAndExcludesEmptyChoice()
    {
        var offline = new OfflineDevice("saved-camera", "Saved Camera");
        var chooser = new TestDeviceChooser(offline, [new DummyDevice("No Device"), offline]);
        var group = EquipmentCatalogReader.ReadGroup(new TestEquipment(chooser), "CameraVM", null);

        Assert.That(group.Devices, Has.Count.EqualTo(1));
        Assert.That(group.Devices![0].Id, Is.EqualTo("saved-camera"));
        Assert.That(group.Devices[0].IsAvailable, Is.False);
        Assert.That(group.Devices[0].IsSelected, Is.True);
        Assert.That(group.SelectedDeviceId, Is.EqualTo("saved-camera"));
        Assert.That(group.IsConnected, Is.Null);
    }

    [Test]
    public void EquipmentCatalogHandlesMissingNinaViewModelProperty()
    {
        var group = EquipmentCatalogReader.ReadGroup(new object(), "CameraVM", null);

        Assert.That(group.Devices, Is.Null);
        Assert.That(group.SelectedDeviceId, Is.Null);
    }

    private sealed record TestEquipment(IDeviceChooserVM DeviceChooserVM)
    {
        public object CameraVM => new { DeviceChooserVM };
    }

    private sealed class TestDeviceChooser(IDevice selected, IList<IDevice> devices) : IDeviceChooserVM
    {
        public IDevice SelectedDevice { get; set; } = selected;
        public bool SetupDialogOpen => false;
        public IList<IDevice> Devices { get; } = devices;
        public Task GetEquipment() => Task.CompletedTask;
    }

    [Test]
    public void SavedImageUsesStableJsonFieldNames()
    {
        var item = new SavedImagePayload("frame.fits", "M31", "Camera", "LIGHT", "L", 60, null, 1);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(item, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.That(json.RootElement.GetProperty("file_name").GetString(), Is.EqualTo("frame.fits"));
        Assert.That(json.RootElement.TryGetProperty("observer", out _), Is.False);
    }

    [Test]
    public void ExposurePlanPreservesImageTypeAndZeroSecondBias()
    {
        var exposure = new ExposurePayload(20, 0, 0, null, null, null, "BIAS");

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(exposure));
        Assert.That(json.RootElement.GetProperty("image_type").GetString(), Is.EqualTo("BIAS"));
        Assert.That(json.RootElement.GetProperty("exposure_seconds").GetDouble(), Is.Zero);
        Assert.That(json.RootElement.GetProperty("gain").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public void CoordinatesMatchTheAstrologerSessionFormat()
    {
        Assert.That(CoordinateFormatter.FormatRa(18.659999000000003), Is.EqualTo("18 39 36.0"));
        Assert.That(CoordinateFormatter.FormatDec(-1.533016), Is.EqualTo("-01 31 58.9"));
        Assert.That(CoordinateFormatter.FormatRa(23.999999999), Is.EqualTo("00 00 00.0"));
        Assert.That(CoordinateFormatter.FormatDec(-0.5 / 3600), Is.EqualTo("-00 00 00.5"));
        Assert.That(CoordinateFormatter.FormatRa(null), Is.Null);
        Assert.That(CoordinateFormatter.FormatDec(double.NaN), Is.Null);
    }

    [Test]
    public void ObservingSiteCoordinatesMatchAstrologerDecimalDegrees()
    {
        Assert.That(CoordinateFormatter.RoundLatitude(60.123456789), Is.EqualTo(60.123457));
        Assert.That(CoordinateFormatter.RoundLongitude(30.299722222222226), Is.EqualTo(30.299722));
        Assert.That(CoordinateFormatter.RoundLatitude(-89.987654321), Is.EqualTo(-89.987654));
        Assert.That(CoordinateFormatter.RoundLongitude(-180), Is.EqualTo(-180));
        Assert.That(CoordinateFormatter.RoundLatitude(90.000001), Is.Null);
        Assert.That(CoordinateFormatter.RoundLongitude(double.PositiveInfinity), Is.Null);
    }

    [Test]
    public void PreparedSimpleSequenceIsPresentButNotRunning()
    {
        var status = new SessionSnapshot(1, false, 0, false, false).ToPayload();

        Assert.That(status.HasSession, Is.True);
        Assert.That(status.Simple, Is.EqualTo(new SequencerStatus(true, false, 1)));
        Assert.That(status.Advanced.IsPresent, Is.False);
    }

    [Test]
    public void SavedAdvancedSequenceWithoutTargetsIsPresent()
    {
        var status = new SessionSnapshot(0, false, 0, false, true).ToPayload();

        Assert.That(status.HasSession, Is.True);
        Assert.That(status.Advanced, Is.EqualTo(new SequencerStatus(true, false, 0)));
    }

    [Test]
    public void EmptySequencersProduceNoSession()
    {
        var status = new SessionSnapshot(0, false, 0, false, false).ToPayload();
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(status));

        Assert.That(status.HasSession, Is.False);
        Assert.That(json.RootElement.GetProperty("has_session").GetBoolean(), Is.False);
        Assert.That(json.RootElement.GetProperty("simple").GetProperty("is_running").GetBoolean(), Is.False);
        Assert.That(json.RootElement.GetProperty("advanced").GetProperty("target_count").GetInt32(), Is.Zero);
    }

    [Test]
    public void MultipleTargetsHaveSeparateSessionRecordsWithStableUnitsAndNulls()
    {
        var first = new ObjectSessionPayload(
            "simple", false, "M31", "M31", 0.712, 41.269,
            55.75, 37.62, 150, null, null, null,
            [new ExposurePayload(20, 0, 60, "L", 100, -10)],
            20, 0, null, null);
        var second = first with { SessionName = "M42", ObjectName = "M42", RaHours = 5.588,
            DecDegrees = -5.391, Exposures = [new ExposurePayload(5, 2, 120, "Ha", 100, -10)],
            PlannedFrames = 5, CapturedFrames = 2 };
        var status = new SessionSnapshot(2, false, 0, false, false).ToPayload([first, second]);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(status));
        var sessions = json.RootElement.GetProperty("sessions");
        Assert.That(sessions.GetArrayLength(), Is.EqualTo(2));
        Assert.That(sessions[0].GetProperty("session_name").GetString(), Is.EqualTo("M31"));
        Assert.That(sessions[1].GetProperty("object_name").GetString(), Is.EqualTo("M42"));
        Assert.That(sessions[0].GetProperty("ra_hours").GetDouble(), Is.EqualTo(0.712));
        Assert.That(sessions[0].GetProperty("ra").GetString(), Is.EqualTo("00 42 43.2"));
        Assert.That(sessions[0].GetProperty("dec").GetString(), Is.EqualTo("41 16 08.4"));
        Assert.That(sessions[0].GetProperty("ambient_temperature_c").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(sessions[0].GetProperty("optical_train").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(sessions[0].GetProperty("exposures")[0].GetProperty("camera_temperature_setpoint_c").GetDouble(), Is.EqualTo(-10));
        Assert.That(sessions[1].GetProperty("captured_frames").GetInt32(), Is.EqualTo(2));
        Assert.That(sessions[1].GetProperty("ended_at_utc").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }
}
