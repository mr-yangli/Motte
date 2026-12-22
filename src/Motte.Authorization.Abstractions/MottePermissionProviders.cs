namespace Motte.Authorization;

/// <summary>Well-known provider names stored in permission grant rows.</summary>
public static class MottePermissionProviders
{
    /// <summary>Provider name used for grants carried by roles.</summary>
    public const string Role = "R";

    /// <summary>Provider name used for grants assigned directly to a user.</summary>
    public const string User = "U";
}
