using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>Web push message encryption (RFC 8291, aes128gcm, one record) and VAPID tokens (RFC 8292).</summary>
public static class WebPushCrypto
{
    private const int RecordSize = 4096;

    /// <summary>Encrypts a payload for one subscription with a fresh key and salt.</summary>
    /// <param name="payload">Plain payload (at most about 3 KB).</param>
    /// <param name="uaPublic">The browser's P-256 key (65 bytes, uncompressed).</param>
    /// <param name="authSecret">The browser's 16-byte auth secret.</param>
    /// <returns>Request body.</returns>
    public static byte[] Encrypt(byte[] payload, byte[] uaPublic, byte[] authSecret)
    {
        using var asKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return Encrypt(payload, uaPublic, authSecret, asKey, RandomNumberGenerator.GetBytes(16));
    }

    /// <summary>Encrypts with a given key and salt (the RFC's example, in tests).</summary>
    /// <param name="payload">Payload.</param>
    /// <param name="uaPublic">Browser key.</param>
    /// <param name="authSecret">Auth secret.</param>
    /// <param name="asKey">Application server key pair for this message.</param>
    /// <param name="salt">16-byte salt.</param>
    /// <returns>Request body: header (salt, record size, key) and ciphertext.</returns>
    public static byte[] Encrypt(byte[] payload, byte[] uaPublic, byte[] authSecret, ECDiffieHellman asKey, byte[] salt)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(uaPublic);
        ArgumentNullException.ThrowIfNull(authSecret);
        ArgumentNullException.ThrowIfNull(asKey);
        ArgumentNullException.ThrowIfNull(salt);
        if (uaPublic.Length != 65 || uaPublic[0] != 0x04 || authSecret.Length != 16 || salt.Length != 16)
        {
            throw new ArgumentException("Invalid subscription keys.");
        }

        if (payload.Length > RecordSize - 16 - 1 - 86)
        {
            throw new ArgumentException("Payload too large.");
        }

        var asPublic = PublicKey(asKey);
        using var ua = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = uaPublic[1..33], Y = uaPublic[33..] },
        });
        var ecdhSecret = asKey.DeriveRawSecretAgreement(ua.PublicKey);

        var keyInfo = Concat(Encoding.ASCII.GetBytes("WebPush: info\0"), uaPublic, asPublic);
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, ecdhSecret, 32, authSecret, keyInfo);
        var prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
        var cek = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
        var nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));

        var plain = Concat(payload, [0x02]); // last-record delimiter, no padding
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var gcm = new AesGcm(cek, 16))
        {
            gcm.Encrypt(nonce, plain, cipher, tag);
        }

        var header = new byte[16 + 4 + 1 + 65];
        salt.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16), RecordSize);
        header[20] = 65;
        asPublic.CopyTo(header, 21);
        return Concat(header, cipher, tag);
    }

    /// <summary>The uncompressed public key of a P-256 key pair.</summary>
    /// <param name="key">Key.</param>
    /// <returns>65 bytes.</returns>
    public static byte[] PublicKey(ECAlgorithm key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var q = key.ExportParameters(false).Q;
        return Concat([0x04], q.X!, q.Y!);
    }

    /// <summary>A VAPID token for one push service.</summary>
    /// <param name="key">The server's signing key.</param>
    /// <param name="audience">Origin of the push service, for example https://fcm.googleapis.com.</param>
    /// <param name="subject">Contact (mailto: or https:), or null to leave the optional claim out.</param>
    /// <param name="expires">Expiry (at most 24 h ahead).</param>
    /// <returns>The Authorization header value.</returns>
    public static string VapidAuthorization(ECDsa key, string audience, string? subject, DateTimeOffset expires)
    {
        ArgumentNullException.ThrowIfNull(key);
        var header = B64("{\"typ\":\"JWT\",\"alg\":\"ES256\"}"u8.ToArray());
        var claimSet = new Dictionary<string, object>
        {
            ["aud"] = audience,
            ["exp"] = expires.ToUnixTimeSeconds(),
        };
        if (subject is not null)
        {
            claimSet["sub"] = subject;
        }

        var claims = B64(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(claimSet));
        var signed = $"{header}.{claims}";
        var signature = key.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"vapid t={signed}.{B64(signature)}, k={B64(PublicKey(key))}";
    }

    /// <summary>base64url without padding.</summary>
    /// <param name="data">Bytes.</param>
    /// <returns>Text.</returns>
    public static string B64(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Reads base64url (padding optional).</summary>
    /// <param name="text">Text.</param>
    /// <returns>Bytes, or null when not base64url.</returns>
    public static byte[]? FromB64(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 400)
        {
            return null;
        }

        var s = text.Replace('-', '+').Replace('_', '/');
        s += new string('=', (4 - (s.Length % 4)) % 4);
        try
        {
            return Convert.FromBase64String(s);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var at = 0;
        foreach (var p in parts)
        {
            p.CopyTo(result, at);
            at += p.Length;
        }

        return result;
    }
}
