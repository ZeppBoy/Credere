using System.Security.Cryptography;
using System.Text;

namespace Credere.Api.Auth.LocalIssuer;

internal static class PasswordCheck
{
    /// <summary>Compares two strings without leaking where they differ or how long the secret is.</summary>
    internal static bool Matches(string? expected, string? supplied)
    {
        if (string.IsNullOrEmpty(expected) || supplied is null)
        {
            return false;
        }

        var left = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var right = SHA256.HashData(Encoding.UTF8.GetBytes(supplied));
        return CryptographicOperations.FixedTimeEquals(left, right);
    }
}
