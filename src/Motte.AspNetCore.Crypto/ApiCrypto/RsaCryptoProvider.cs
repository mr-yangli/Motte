using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Motte.Caching;

namespace Motte.AspNetCore.Crypto;

/// <inheritdoc />
public sealed class RsaCryptoProvider : IRsaCryptoProvider
{
    private const string RsaKeyCacheKey = "motte:api-crypto:rsa:default";
    private const string RsaKeyLockName = "motte:api-crypto:rsa:lock";
    private const int KeySize = 2048;
    private static readonly TimeSpan RevalidateInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan KeyCacheTtl = TimeSpan.FromDays(3650);

    private readonly SemaphoreSlim _sync = new(1, 1);
    private readonly MotteApiCryptoOptions _options;
    private readonly IMotteCache _cache;
    private readonly TimeProvider _timeProvider;

    private volatile RSA? _rsa;
    private volatile bool _configured;
    private volatile string? _publicKeyPem;
    private long _checkedAtTicks;

    /// <summary>Gets or sets the logger.</summary>
    public ILogger<RsaCryptoProvider> Logger { get; set; } = NullLogger<RsaCryptoProvider>.Instance;

    /// <summary>Creates the provider.</summary>
    public RsaCryptoProvider(
        IOptions<MotteApiCryptoOptions> options,
        IMotteCache cache,
        TimeProvider timeProvider)
    {
        _options = options.Value;
        _cache = cache;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async ValueTask<string> GetPublicKeyPemAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        return _publicKeyPem!;
    }

    /// <inheritdoc />
    public async ValueTask<byte[]> DecryptSessionKeyAsync(
        string encryptedKeyBase64,
        CancellationToken cancellationToken = default)
        => await DecryptAsync(encryptedKeyBase64, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<byte[]> DecryptAsync(
        string ciphertextBase64,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        return _rsa!.Decrypt(Convert.FromBase64String(ciphertextBase64), RSAEncryptionPadding.OaepSHA256);
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (IsFresh())
        {
            return;
        }

        await _sync.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsFresh())
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(_options.RsaPrivateKey))
            {
                if (!_configured)
                {
                    var configured = RSA.Create();
                    configured.ImportFromPem(_options.RsaPrivateKey);
                    _publicKeyPem = string.IsNullOrWhiteSpace(_options.RsaPublicKey)
                        ? configured.ExportSubjectPublicKeyInfoPem()
                        : _options.RsaPublicKey;
                    _rsa = configured;
                    _configured = true;
                }

                return;
            }

            var entry = await _cache.GetAsync<CryptoRsaKeyCacheItem>(RsaKeyCacheKey, cancellationToken)
                .ConfigureAwait(false);
            var cached = entry?.Value ?? await GenerateAsync(cancellationToken).ConfigureAwait(false);
            Adopt(cached);
            Interlocked.Exchange(ref _checkedAtTicks, _timeProvider.GetUtcNow().Ticks);
        }
        finally
        {
            _sync.Release();
        }
    }

    private bool IsFresh()
        => _rsa is not null
            && (_configured
                || _timeProvider.GetUtcNow().Ticks - Interlocked.Read(ref _checkedAtTicks) < RevalidateInterval.Ticks);

    private async Task<CryptoRsaKeyCacheItem> GenerateAsync(CancellationToken cancellationToken)
    {
        var cached = await _cache.GetAsync<CryptoRsaKeyCacheItem>(RsaKeyCacheKey, cancellationToken)
            .ConfigureAwait(false);
        if (cached?.Value is { } existing)
        {
            return existing;
        }

        Logger.LogInformation("ApiCrypto RSA key pair is not configured; generating one and storing it in the cache.");
        var generated = RSA.Create(KeySize);
        var item = new CryptoRsaKeyCacheItem
        {
            PublicKeyPem = generated.ExportSubjectPublicKeyInfoPem(),
            PrivateKeyPem = generated.ExportPkcs8PrivateKeyPem(),
        };
        await _cache.SetAsync(RsaKeyCacheKey, item, KeyCacheTtl, cancellationToken).ConfigureAwait(false);
        return item;
    }

    private void Adopt(CryptoRsaKeyCacheItem cached)
    {
        if (_rsa is not null && string.Equals(_publicKeyPem, cached.PublicKeyPem, StringComparison.Ordinal))
        {
            return;
        }

        var restored = RSA.Create();
        restored.ImportFromPem(cached.PrivateKeyPem);
        _publicKeyPem = cached.PublicKeyPem;
        _rsa = restored;
        Logger.LogInformation("ApiCrypto adopted the RSA key pair held in the cache.");
    }
}
