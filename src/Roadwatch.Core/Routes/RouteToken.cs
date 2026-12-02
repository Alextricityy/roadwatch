using System.Security.Cryptography;
using System.Text;

namespace Roadwatch.Core.Routes;

/// <summary>
/// A route's secret link. There are no accounts: whoever has the token can see and delete the route, so it's 128
/// random bits. Only its SHA-256 is stored, so a copy of the database doesn't hand out working links.
/// </summary>
public static class RouteToken
{
    /// <summary>A new token: 16 random bytes, base64url without padding (22 characters).</summary>
    public static string New() => Base64Url(RandomNumberGenerator.GetBytes(16));

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    /// <summary>Cheap shape check before touching the database: base64url, 8 to 64 characters.</summary>
    public static bool LooksValid(string? token) =>
        token is { Length: >= 8 and <= 64 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
