namespace Motte.Sms;

/// <summary>Business purpose of an SMS, kept explicit so application policies can treat categories differently.</summary>
public enum MotteSmsPurpose
{
    /// <summary>Login, registration, password reset or another verification code.</summary>
    Verification = 0,

    /// <summary>An order, payment, account security or other non-marketing notification.</summary>
    Transactional = 1,

    /// <summary>Promotional or marketing content, subject to consent and opt-out rules.</summary>
    Marketing = 2,
}
