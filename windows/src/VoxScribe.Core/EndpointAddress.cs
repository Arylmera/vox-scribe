namespace VoxScribe.Core;

/// <summary>Reads a gateway address as a person types it.</summary>
public static class EndpointAddress
{
    /// <summary>
    /// <paramref name="typed"/> with <c>http://</c> in front when it names no scheme, or null when it
    /// is empty or no web address. What this returns can always be made into a <see cref="Uri"/>.
    /// </summary>
    public static string? Complete(string? typed)
    {
        var text = typed?.Trim();
        if (string.IsNullOrEmpty(text)) return null;

        if (!text.Contains("://", StringComparison.Ordinal)) text = "http://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? text
            : null;
    }
}
