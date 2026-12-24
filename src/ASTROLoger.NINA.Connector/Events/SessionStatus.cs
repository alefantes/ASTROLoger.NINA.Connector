using System.Text.Json.Serialization;

namespace ASTROLoger.NINA.Connector.Events;

public sealed record SequencerStatus(
    [property: JsonPropertyName("is_present")] bool IsPresent,
    [property: JsonPropertyName("is_running")] bool IsRunning,
    [property: JsonPropertyName("target_count")] int TargetCount);

public sealed record SessionStatusPayload(
    [property: JsonPropertyName("has_session")] bool HasSession,
    [property: JsonPropertyName("simple")] SequencerStatus Simple,
    [property: JsonPropertyName("advanced")] SequencerStatus Advanced,
    [property: JsonPropertyName("sessions")] IReadOnlyList<ObjectSessionPayload> Sessions);

public sealed record ExposurePayload(
    [property: JsonPropertyName("planned_count")] int? PlannedCount,
    [property: JsonPropertyName("captured_count")] int CapturedCount,
    [property: JsonPropertyName("exposure_seconds")] double? ExposureSeconds,
    [property: JsonPropertyName("filter")] string? Filter,
    [property: JsonPropertyName("gain")] int? Gain,
    [property: JsonPropertyName("camera_temperature_setpoint_c")] double? CameraTemperatureSetpointC,
    [property: JsonPropertyName("image_type")] string? ImageType = null);

public sealed record ObjectSessionPayload(
    [property: JsonPropertyName("sequence_type")] string SequenceType,
    [property: JsonPropertyName("is_running")] bool IsRunning,
    [property: JsonPropertyName("session_name")] string? SessionName,
    [property: JsonPropertyName("object_name")] string? ObjectName,
    [property: JsonPropertyName("ra_hours")] double? RaHours,
    [property: JsonPropertyName("dec_degrees")] double? DecDegrees,
    [property: JsonPropertyName("latitude_degrees"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? LatitudeDegrees,
    [property: JsonPropertyName("longitude_degrees"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? LongitudeDegrees,
    [property: JsonPropertyName("elevation_m"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ElevationM,
    [property: JsonPropertyName("ambient_temperature_c")] double? AmbientTemperatureC,
    [property: JsonPropertyName("humidity_percent")] double? HumidityPercent,
    [property: JsonPropertyName("optical_train")] string? OpticalTrain,
    [property: JsonPropertyName("exposures")] IReadOnlyList<ExposurePayload> Exposures,
    [property: JsonPropertyName("planned_frames")] int? PlannedFrames,
    [property: JsonPropertyName("captured_frames")] int CapturedFrames,
    [property: JsonPropertyName("started_at_utc")] DateTimeOffset? StartedAtUtc,
    [property: JsonPropertyName("ended_at_utc")] DateTimeOffset? EndedAtUtc)
{
    [JsonPropertyName("ra")]
    public string? Ra => CoordinateFormatter.FormatRa(RaHours);

    [JsonPropertyName("dec")]
    public string? Dec => CoordinateFormatter.FormatDec(DecDegrees);
}

public sealed record SessionSnapshot(
    int SimpleTargetCount,
    bool SimpleRunning,
    int AdvancedTargetCount,
    bool AdvancedRunning,
    bool AdvancedHasSavePath)
{
    public SessionStatusPayload ToPayload(IReadOnlyList<ObjectSessionPayload>? sessions = null)
    {
        var simple = new SequencerStatus(SimpleTargetCount > 0 || SimpleRunning, SimpleRunning, SimpleTargetCount);
        var advanced = new SequencerStatus(
            AdvancedTargetCount > 0 || AdvancedRunning || AdvancedHasSavePath,
            AdvancedRunning,
            AdvancedTargetCount);
        return new SessionStatusPayload(simple.IsPresent || advanced.IsPresent, simple, advanced,
            sessions ?? Array.Empty<ObjectSessionPayload>());
    }
}
