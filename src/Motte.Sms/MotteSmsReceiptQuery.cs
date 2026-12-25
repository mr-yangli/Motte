namespace Motte.Sms;

/// <summary>Identifies one accepted message for a delivery receipt query.</summary>
public sealed record MotteSmsReceiptQuery
{
    /// <summary>Provider message id returned by <see cref="IMotteSmsSender.SendAsync"/>.</summary>
    public required string ProviderMessageId { get; init; }

    /// <summary>Target phone number the message was sent to.</summary>
    public required string PhoneNumber { get; init; }

    /// <summary>Calendar date on which the provider accepted the message, in the provider's local date.</summary>
    public required DateOnly SendDate { get; init; }
}
