using System.Text.Json.Serialization;

namespace ASTROLoger.NINA.Connector.Events;

public sealed record FilterPayload(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("position")] int Position);

public sealed record EquipmentCatalogDevicePayload(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("display_name")] string DisplayName,
    [property: JsonPropertyName("category")] string? Category,
    [property: JsonPropertyName("is_available")] bool IsAvailable,
    [property: JsonPropertyName("is_selected")] bool IsSelected,
    [property: JsonPropertyName("is_connected")] bool IsConnected);

public sealed record EquipmentDevicePayload(
    [property: JsonPropertyName("is_connected")] bool? IsConnected,
    [property: JsonPropertyName("filters")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<FilterPayload>? Filters = null,
    [property: JsonPropertyName("devices")] IReadOnlyList<EquipmentCatalogDevicePayload>? Devices = null,
    [property: JsonPropertyName("selected_device_id")] string? SelectedDeviceId = null,
    [property: JsonPropertyName("connected_device_id")] string? ConnectedDeviceId = null);

public sealed record EquipmentSnapshotPayload(
    [property: JsonPropertyName("camera")] EquipmentDevicePayload Camera,
    [property: JsonPropertyName("mount")] EquipmentDevicePayload Mount,
    [property: JsonPropertyName("focuser")] EquipmentDevicePayload Focuser,
    [property: JsonPropertyName("filter_wheel")] EquipmentDevicePayload FilterWheel,
    [property: JsonPropertyName("rotator")] EquipmentDevicePayload Rotator,
    [property: JsonPropertyName("guider")] EquipmentDevicePayload Guider,
    [property: JsonPropertyName("dome")] EquipmentDevicePayload Dome,
    [property: JsonPropertyName("flat_device")] EquipmentDevicePayload FlatDevice,
    [property: JsonPropertyName("weather")] EquipmentDevicePayload Weather,
    [property: JsonPropertyName("switch")] EquipmentDevicePayload Switch,
    [property: JsonPropertyName("safety_monitor")] EquipmentDevicePayload SafetyMonitor);
