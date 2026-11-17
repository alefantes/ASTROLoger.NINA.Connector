using System.Text.Json.Serialization;

namespace ASTROLoger.NINA.Connector.Events;

public sealed record FilterPayload(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("position")] int Position);

public sealed record EquipmentDevicePayload(
    [property: JsonPropertyName("is_connected")] bool? IsConnected,
    [property: JsonPropertyName("filters")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<FilterPayload>? Filters = null);

public sealed record EquipmentSnapshotPayload(
    [property: JsonPropertyName("camera")] EquipmentDevicePayload Camera,
    [property: JsonPropertyName("mount")] EquipmentDevicePayload Mount,
    [property: JsonPropertyName("focuser")] EquipmentDevicePayload Focuser,
    [property: JsonPropertyName("filter_wheel")] EquipmentDevicePayload FilterWheel);
