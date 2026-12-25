using Motte.Results;

namespace Motte.Sms;

/// <summary>
/// Provider-neutral SMS sender. The host selects one provider; callers send one template message per call.
/// </summary>
/// <remarks>
/// <para>
/// A successful send means the provider accepted the message for delivery, not that the handset received it.
/// Use <see cref="QueryAsync"/> with the returned provider message id to read the asynchronous delivery state.
/// </para>
/// <para>
/// Providers must never include phone numbers, verification codes, template parameters, credentials, or raw
/// provider error text in returned <see cref="MotteError"/> messages. Callers must not log those values either.
/// </para>
/// <para>
/// A transport timeout can mean the provider accepted the message while the response was lost. Callers that
/// may retry a failed send should reuse the same <see cref="MotteSmsMessage.IdempotencyKey"/>; the contract
/// forwards it when the provider supports a reference field, but providers are not required to deduplicate,
/// so duplicate delivery remains an explicit possibility.
/// </para>
/// </remarks>
public interface IMotteSmsSender
{
    /// <summary>The provider name, matching the provider options' <c>ProviderName</c> constant.</summary>
    string Name { get; }

    /// <summary>Sends one template message, with bounded provider retries for transient failures.</summary>
    /// <param name="message">Target, template, validated parameters, purpose, and optional correlation fields.</param>
    /// <param name="cancellationToken">
    /// Cancels the wait. Cancellation is not a provider failure and is propagated as
    /// <see cref="OperationCanceledException"/>; a message already handed to the provider may still be sent.
    /// </param>
    /// <returns>The provider message id on acceptance, or a stable mapped failure.</returns>
    ValueTask<MotteResult<MotteSmsSendResult>> SendAsync(
        MotteSmsMessage message,
        CancellationToken cancellationToken = default);

    /// <summary>Reads the asynchronous delivery state for a previously accepted message.</summary>
    /// <param name="query">Provider message id, target phone number and the send date.</param>
    /// <param name="cancellationToken">Cancels the wait and propagates as <see cref="OperationCanceledException"/>.</param>
    /// <returns>The delivery state, or a stable mapped failure including <c>Sms.ReceiptNotFound</c>.</returns>
    ValueTask<MotteResult<MotteSmsReceipt>> QueryAsync(
        MotteSmsReceiptQuery query,
        CancellationToken cancellationToken = default);
}
