using System.Text;

namespace SpaceDeck.Core.Export;

/// <summary>
/// Reads a paired device's token from the Authorization header of a <c>/data.json</c> or <c>/metrics</c> request.
/// Tools send it in one of two ways: as a bearer token (Prometheus' <c>authorization</c>/<c>bearer_token</c>, curl), or
/// as HTTP Basic credentials (Home Assistant's Libre Hardware Monitor integration has only a user name and password).
/// </summary>
public static class EndpointAuth
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// The token in <paramref name="authorization"/>: <c>Bearer &lt;token&gt;</c>, or <c>Basic</c> with the token as
    /// the password (any user name) or, with no password, as the user name. Null when there is none.
    /// </summary>
    public static string? TokenFrom(string? authorization)
    {
        var header = authorization?.Trim() ?? "";
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var token = header[7..].Trim();
            return token.Length == 0 ? null : token;
        }

        if (!header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var encoded = header[6..].Trim();
        var bytes = new byte[(encoded.Length * 3 / 4) + 3];
        if (!Convert.TryFromBase64String(encoded, bytes, out var length))
        {
            return null;
        }

        string credentials;
        try
        {
            credentials = StrictUtf8.GetString(bytes, 0, length);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        var colon = credentials.IndexOf(':', StringComparison.Ordinal);
        var password = colon < 0 ? "" : credentials[(colon + 1)..];
        var user = colon < 0 ? credentials : credentials[..colon];
        var result = password.Length > 0 ? password : user;
        return result.Length == 0 ? null : result;
    }
}
