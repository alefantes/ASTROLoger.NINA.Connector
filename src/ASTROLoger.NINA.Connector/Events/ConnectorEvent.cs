using System.Text.Json.Serialization;

namespace ASTROLoger.NINA.Connector.Events;

public sealed record ConnectorEvent(
    [property: JsonPropertyName("event_id")] Guid EventId,
    [property: JsonPropertyName("event_type")] string EventType,
    [property: JsonPropertyName("occurred_at_utc")] DateTimeOffset OccurredAtUtc,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("payload")] object Payload);

public sealed record SavedImagePayload(
    [property: JsonPropertyName("file_name")] string? FileName,
    [property: JsonPropertyName("target_name")] string? TargetName,
    [property: JsonPropertyName("camera_name")] string? CameraName,
    [property: JsonPropertyName("image_type")] string? ImageType,
    [property: JsonPropertyName("filter")] string? Filter,
    [property: JsonPropertyName("exposure_seconds")] double? ExposureSeconds,
    [property: JsonPropertyName("exposure_started_at_utc")] DateTimeOffset? ExposureStartedAtUtc,
    [property: JsonPropertyName("exposure_number")] int? ExposureNumber);

public sealed record ImageFailurePayload(
    [property: JsonPropertyName("file_name")] string? FileName,
    [property: JsonPropertyName("failure_stage")] string FailureStage,
    [property: JsonPropertyName("disk_full")] bool IsDiskFull,
    [property: JsonPropertyName("exception_type")] string? ExceptionType);
