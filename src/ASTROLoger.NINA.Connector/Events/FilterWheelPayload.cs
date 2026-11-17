using System.Text.Json.Serialization;

namespace ASTROLoger.NINA.Connector.Events;

public sealed record FilterPayload(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("position")] int Position);

public sealed record FilterWheelPayload(
    [property: JsonPropertyName("is_connected")] bool IsConnected,
    [property: JsonPropertyName("filters")] IReadOnlyList<FilterPayload> Filters);
