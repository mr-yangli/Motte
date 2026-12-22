namespace Motte.AspNetCore.Crypto;

/// <summary>Direction of payload encryption for an endpoint.</summary>
public enum CryptoMode
{
    /// <summary>Encrypt both request and response bodies.</summary>
    Both,

    /// <summary>Encrypt only the request body.</summary>
    RequestOnly,

    /// <summary>Encrypt only the response body.</summary>
    ResponseOnly,
}
