using System.Text.Json.Serialization;

namespace ASTROLoger.NINA.Connector.Events;

public sealed record SequencerStatus(
    [property: JsonPropertyName("is_present")] bool IsPresent,
    [property: JsonPropertyName("is_running")] bool IsRunning,
    [property: JsonPropertyName("target_count")] int TargetCount);

public sealed record SessionStatusPayload(
    [property: JsonPropertyName("has_session")] bool HasSession,
    [property: JsonPropertyName("simple")] SequencerStatus Simple,
    [property: JsonPropertyName("advanced")] SequencerStatus Advanced);

public sealed record SessionSnapshot(
    int SimpleTargetCount,
    bool SimpleRunning,
    int AdvancedTargetCount,
    bool AdvancedRunning,
    bool AdvancedHasSavePath)
{
    public SessionStatusPayload ToPayload()
    {
        var simple = new SequencerStatus(SimpleTargetCount > 0 || SimpleRunning, SimpleRunning, SimpleTargetCount);
        var advanced = new SequencerStatus(
            AdvancedTargetCount > 0 || AdvancedRunning || AdvancedHasSavePath,
            AdvancedRunning,
            AdvancedTargetCount);
        return new SessionStatusPayload(simple.IsPresent || advanced.IsPresent, simple, advanced);
    }
}
