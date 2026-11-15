using System.Text.Json.Serialization;

namespace ASTROLoger.NINA.Connector.Events;

public sealed record SavedImagePayload(
    [property: JsonPropertyName("file_name")] string? FileName,
    [property: JsonPropertyName("target_name")] string? TargetName,
    [property: JsonPropertyName("camera_name")] string? CameraName,
    [property: JsonPropertyName("image_type")] string? ImageType,
    [property: JsonPropertyName("filter")] string? Filter,
    [property: JsonPropertyName("exposure_seconds")] double? ExposureSeconds,
    [property: JsonPropertyName("exposure_started_at_utc")] DateTimeOffset? ExposureStartedAtUtc,
    [property: JsonPropertyName("exposure_number")] int? ExposureNumber);
