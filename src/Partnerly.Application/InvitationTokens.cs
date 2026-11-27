using System.Security.Cryptography;
using System.Text;

namespace Partnerly.Application;

/// <summary>256-bit random invitation tokens. Only the SHA-256 hash is persisted; the raw token exists in the email link.</summary>
public static class InvitationTokens
{
    public static string Create() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim())));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
