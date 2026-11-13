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
}
