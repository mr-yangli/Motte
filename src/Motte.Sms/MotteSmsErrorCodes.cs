namespace Motte.Sms;

/// <summary>
/// Stable codes the SMS surface answers with. Changing one is a breaking change for callers that branch on it.
/// </summary>
public static class MotteSmsErrorCodes
{
    /// <summary>The message is missing a target, template, purpose, or contains malformed parameters.</summary>
    public const string InvalidMessage = "Sms.InvalidMessage";

    /// <summary>The receipt query is missing a message id, target, or send date.</summary>
    public const string InvalidQuery = "Sms.InvalidQuery";

    /// <summary>The provider has no receipt record matching the message id, target, and send date.</summary>
    public const string ReceiptNotFound = "Sms.ReceiptNotFound";

    /// <summary>The provider could not be reached or did not confirm acceptance; a send may still have succeeded.</summary>
    public const string ProviderUnavailable = "Sms.ProviderUnavailable";

    /// <summary>The provider rate-limited the request or reported a frequency/quota limit.</summary>
    public const string RateLimited = "Sms.Provider.RateLimited";

    /// <summary>The provider account has insufficient balance to send messages.</summary>
    public const string InsufficientBalance = "Sms.Provider.InsufficientBalance";

    /// <summary>The provider account is out of service, absent, or disabled.</summary>
    public const string AccountUnavailable = "Sms.Provider.AccountUnavailable";

    /// <summary>The provider rejected the template id or its parameters.</summary>
    public const string TemplateRejected = "Sms.Provider.TemplateRejected";

    /// <summary>The provider rejected the configured signature.</summary>
    public const string SignatureRejected = "Sms.Provider.SignatureRejected";

    /// <summary>The provider rejected the target phone number.</summary>
    public const string TargetRejected = "Sms.Provider.TargetRejected";

    /// <summary>The provider rejected the configured credentials or their permissions.</summary>
    public const string AuthorizationFailed = "Sms.Provider.AuthorizationFailed";

    /// <summary>The provider rejected the request for another reason; raw provider text is not exposed.</summary>
    public const string Rejected = "Sms.Provider.Rejected";
}
