using System.Security.Cryptography;
using Jellyfin.Plugin.DownloadProgress.Configuration;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>The server's VAPID key pair: made on first use, the private half kept in the secret store.</summary>
public sealed class VapidKeys : IDisposable
{
    private readonly SecretStore _secrets;
    private readonly Lock _lock = new();
    private ECDsa? _key;

    /// <summary>Initializes a new instance of the <see cref="VapidKeys"/> class.</summary>
    /// <param name="secrets">Secret store.</param>
    public VapidKeys(SecretStore secrets) => _secrets = secrets;

    /// <summary>Gets the public key browsers subscribe with (base64url).</summary>
    public string PublicKey => WebPushCrypto.B64(WebPushCrypto.PublicKey(Key));

    /// <summary>Gets the signing key.</summary>
    public ECDsa Key
    {
        get
        {
            lock (_lock)
            {
                if (_key is not null)
                {
                    return _key;
                }

                var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var stored = _secrets.Get(SecretName.VapidPrivateKey);
                if (stored is not null)
                {
                    key.ImportPkcs8PrivateKey(Convert.FromBase64String(stored), out _);
                }
                else
                {
                    _secrets.Set(SecretName.VapidPrivateKey, Convert.ToBase64String(key.ExportPkcs8PrivateKey()));
                }

                _key = key;
                return key;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => _key?.Dispose();
}
