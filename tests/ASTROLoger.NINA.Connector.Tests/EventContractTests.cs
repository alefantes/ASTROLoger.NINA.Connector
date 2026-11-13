using ASTROLoger.NINA.Connector.Events;
using NUnit.Framework;
using System.Text.Json;

namespace ASTROLoger.NINA.Connector.Tests;

[TestFixture]
public sealed class EventContractTests
{
    [TestCase("http://127.0.0.1:8000", "/api/v1/plugins/nina/events", "http://127.0.0.1:8000/api/v1/plugins/nina/events")]
    [TestCase("https://example.test/root/", "api/nina/events", "https://example.test/api/nina/events")]
    public void EventEndpointCombinesBaseAndPath(string baseUrl, string path, string expected)
    {
        Assert.That(EventEndpoint.TryCreate(baseUrl, path)?.ToString(), Is.EqualTo(expected));
    }

    [TestCase("file:///tmp/events", "/events")]
    [TestCase("http://localhost:8000", "")]
    [TestCase("not a URL", "/events")]
    public void EventEndpointRejectsInvalidConfiguration(string baseUrl, string path)
    {
        Assert.That(EventEndpoint.TryCreate(baseUrl, path), Is.Null);
    }

    [Test]
    public void EventEnvelopeUsesStableJsonFieldNames()
    {
        var item = new ConnectorEvent(
            Guid.Parse("302d7af7-e2a1-4351-8e22-7cb895adb6e2"),
            "image.saved",
            DateTimeOffset.Parse("2026-11-13T12:00:00Z"),
            "N.I.N.A.",
            new SavedImagePayload("frame.fits", "M31", "Camera", "LIGHT", "L", 60, null, 1));

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(item, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.That(json.RootElement.GetProperty("event_type").GetString(), Is.EqualTo("image.saved"));
        Assert.That(json.RootElement.GetProperty("payload").GetProperty("file_name").GetString(), Is.EqualTo("frame.fits"));
        Assert.That(json.RootElement.GetProperty("payload").TryGetProperty("observer", out _), Is.False);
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
        Assert.That(sessions[0].GetProperty("ambient_temperature_c").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(sessions[0].GetProperty("optical_train").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(sessions[0].GetProperty("exposures")[0].GetProperty("camera_temperature_setpoint_c").GetDouble(), Is.EqualTo(-10));
        Assert.That(sessions[1].GetProperty("captured_frames").GetInt32(), Is.EqualTo(2));
        Assert.That(sessions[1].GetProperty("ended_at_utc").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }
}
