namespace Motte.Sms;

/// <summary>Delivery state reported by the provider for one accepted message.</summary>
/// <param name="Provider">Provider name that answered the query.</param>
/// <param name="ProviderMessageId">Provider message id the query matched.</param>
/// <param name="Status">Mapped delivery state; raw provider status text is not exposed.</param>
public sealed record MotteSmsReceipt(
    string Provider,
    string ProviderMessageId,
    MotteSmsDeliveryStatus Status);
