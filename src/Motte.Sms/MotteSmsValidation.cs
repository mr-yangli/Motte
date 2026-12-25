using Motte.Results;

namespace Motte.Sms;

/// <summary>Contract validation shared by every SMS provider, so callers get the same failures everywhere.</summary>
public static class MotteSmsValidation
{
    /// <summary>Maximum length of an idempotency key or correlation id forwarded to a provider reference field.</summary>
    public const int MaxReferenceLength = 256;

    /// <summary>Maximum length of a provider template code accepted by the contract.</summary>
    public const int MaxTemplateCodeLength = 64;

    /// <summary>Maximum number of template parameters accepted by the contract.</summary>
    public const int MaxTemplateParameterCount = 32;

    /// <summary>Maximum length of a template parameter name.</summary>
    public const int MaxTemplateParameterKeyLength = 64;

    /// <summary>Maximum length of a template parameter value.</summary>
    public const int MaxTemplateParameterValueLength = 512;

    /// <summary>Minimum number of digits in a target phone number.</summary>
    public const int MinPhoneDigits = 6;

    /// <summary>Maximum number of digits in a target phone number.</summary>
    public const int MaxPhoneDigits = 20;

    /// <summary>Validates a message before any provider call, returning a stable failure or <see langword="null"/>.</summary>
    public static MotteError? Validate(MotteSmsMessage? message)
    {
        if (message is null)
        {
            return InvalidMessage("The SMS message is required.");
        }

        if (!IsValidPhoneNumber(message.PhoneNumber))
        {
            return InvalidMessage("The SMS target phone number must be one number with an optional leading '+' and 6 to 20 digits.");
        }

        if (string.IsNullOrWhiteSpace(message.TemplateCode) || message.TemplateCode.Trim().Length > MaxTemplateCodeLength)
        {
            return InvalidMessage($"The SMS template code is required and must not exceed {MaxTemplateCodeLength} characters.");
        }

        if (!Enum.IsDefined(message.Purpose))
        {
            return InvalidMessage("The SMS purpose must be a defined MotteSmsPurpose value.");
        }

        if (message.TemplateParameters is null)
        {
            return InvalidMessage("The SMS template parameters collection must not be null; use an empty collection when the template has none.");
        }

        if (message.TemplateParameters.Count > MaxTemplateParameterCount)
        {
            return InvalidMessage($"The SMS message must not contain more than {MaxTemplateParameterCount} template parameters.");
        }

        foreach (var pair in message.TemplateParameters)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > MaxTemplateParameterKeyLength)
            {
                return InvalidMessage($"Each template parameter name is required and must not exceed {MaxTemplateParameterKeyLength} characters.");
            }

            if (pair.Value is null)
            {
                return InvalidMessage("Template parameter values must not be null.");
            }

            if (pair.Value.Length > MaxTemplateParameterValueLength)
            {
                return InvalidMessage($"Each template parameter value must not exceed {MaxTemplateParameterValueLength} characters.");
            }
        }

        if (!IsValidReference(message.IdempotencyKey) || !IsValidReference(message.CorrelationId))
        {
            return InvalidMessage($"Idempotency and correlation ids must not be blank and must not exceed {MaxReferenceLength} characters.");
        }

        return null;
    }

    /// <summary>Validates a receipt query before any provider call, returning a stable failure or <see langword="null"/>.</summary>
    public static MotteError? Validate(MotteSmsReceiptQuery? query)
    {
        if (query is null)
        {
            return InvalidQuery("The SMS receipt query is required.");
        }

        if (string.IsNullOrWhiteSpace(query.ProviderMessageId) || query.ProviderMessageId.Trim().Length > MaxReferenceLength)
        {
            return InvalidQuery($"The provider message id is required and must not exceed {MaxReferenceLength} characters.");
        }

        if (!IsValidPhoneNumber(query.PhoneNumber))
        {
            return InvalidQuery("The receipt query phone number must be one number with an optional leading '+' and 6 to 20 digits.");
        }

        if (query.SendDate == default)
        {
            return InvalidQuery("The receipt query send date is required.");
        }

        return null;
    }

    /// <summary>Whether <paramref name="value"/> is one optional-<c>+</c> phone number with 6 to 20 digits.</summary>
    public static bool IsValidPhoneNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        var digits = trimmed.StartsWith('+') ? trimmed.AsSpan(1) : trimmed.AsSpan();
        if (digits.Length is < MinPhoneDigits or > MaxPhoneDigits)
        {
            return false;
        }

        foreach (var character in digits)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    static bool IsValidReference(string? value)
        => value is null || (!string.IsNullOrWhiteSpace(value) && value.Length <= MaxReferenceLength);

    static MotteError InvalidMessage(string message)
        => new(MotteSmsErrorCodes.InvalidMessage, message);

    static MotteError InvalidQuery(string message)
        => new(MotteSmsErrorCodes.InvalidQuery, message);
}
