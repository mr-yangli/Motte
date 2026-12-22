namespace Motte.AspNetCore.Crypto;

/// <summary>Exempts an endpoint from negotiated API encryption.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class MotteSkipEncryptAttribute : Attribute;
