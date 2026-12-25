namespace Motte.Sms;

/// <summary>The provider accepted a message; delivery is tracked separately through a receipt query.</summary>
/// <param name="Provider">Provider name that accepted the message.</param>
/// <param name="ProviderMessageId">Provider-assigned message id used to query delivery state.</param>
/// <param name="RequestId">Optional provider request id for support correlation; never a secret.</param>
public sealed record MotteSmsSendResult(
    string Provider,
    string ProviderMessageId,
    string? RequestId = null);
