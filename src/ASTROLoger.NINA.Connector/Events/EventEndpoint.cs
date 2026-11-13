namespace ASTROLoger.NINA.Connector.Events;

public static class EventEndpoint
{
    public static Uri? TryCreate(string? baseUrl, string? eventPath)
    {
        if (!Uri.TryCreate(baseUrl?.Trim(), UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        var path = eventPath?.Trim();
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (!path.StartsWith('/')) path = "/" + path;
        return Uri.TryCreate(baseUri, path, out var endpoint) ? endpoint : null;
    }
}
