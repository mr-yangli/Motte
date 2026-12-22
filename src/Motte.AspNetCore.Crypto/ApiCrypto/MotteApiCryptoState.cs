using Microsoft.Extensions.Options;

namespace Motte.AspNetCore.Crypto;

/// <inheritdoc />
internal sealed class MotteApiCryptoState(IOptions<MotteApiCryptoOptions> options) : IMotteApiCryptoState
{
    /// <inheritdoc />
    public ValueTask<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(options.Value.Enable);
    }
}
