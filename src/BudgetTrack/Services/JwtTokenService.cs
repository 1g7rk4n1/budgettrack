using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BudgetTrack.Services;

public sealed record TokenPayload(string UserId, string Email, string FullName, long Exp);

/// <summary>
/// RFC 7519 standardına uygun HMAC-SHA256 (HS256) JWT (JSON Web Token) üretici ve doğrulayıcı.
/// Harici paket bağımlılığı olmadan .NET kriptografi API'si ile çalışır.
/// </summary>
public sealed class JwtTokenService
{
    private readonly byte[] _secretBytes;

    public JwtTokenService(string secretKey)
    {
        _secretBytes = Encoding.UTF8.GetBytes(secretKey);
    }

    public string GenerateToken(string userId, string email, string fullName, TimeSpan? lifetime = null)
    {
        var headerJson = JsonSerializer.Serialize(new { alg = "HS256", typ = "JWT" });
        var exp = DateTimeOffset.UtcNow.Add(lifetime ?? TimeSpan.FromHours(12)).ToUnixTimeSeconds();
        var payloadJson = JsonSerializer.Serialize(new
        {
            sub = userId,
            email,
            name = fullName,
            exp
        });

        var headerEncoded = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
        var payloadEncoded = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        var unsignedToken = $"{headerEncoded}.{payloadEncoded}";
        var signature = ComputeSignature(unsignedToken);

        return $"{unsignedToken}.{signature}";
    }

    public TokenPayload? ValidateToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var parts = token.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        var unsignedToken = $"{parts[0]}.{parts[1]}";
        var expectedSignature = ComputeSignature(unsignedToken);

        // Sabit zamanlı imza doğrulaması
        var sigBytes = Encoding.UTF8.GetBytes(parts[2]);
        var expectedBytes = Encoding.UTF8.GetBytes(expectedSignature);
        if (!CryptographicOperations.FixedTimeEquals(sigBytes, expectedBytes))
        {
            return null;
        }

        try
        {
            var payloadBytes = Base64UrlDecode(parts[1]);
            using var doc = JsonDocument.Parse(payloadBytes);
            var root = doc.RootElement;

            var exp = root.GetProperty("exp").GetInt64();
            if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= exp)
            {
                return null; // Token süresi dolmuş
            }

            var userId = root.GetProperty("sub").GetString() ?? "";
            var email = root.GetProperty("email").GetString() ?? "";
            var name = root.GetProperty("name").GetString() ?? "";

            return string.IsNullOrEmpty(userId) ? null : new TokenPayload(userId, email, name, exp);
        }
        catch
        {
            return null;
        }
    }

    private string ComputeSignature(string input)
    {
        using var hmac = new HMACSHA256(_secretBytes);
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(input));
        return Base64UrlEncode(hash);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string input)
    {
        var padded = input.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        return Convert.FromBase64String(padded);
    }
}
