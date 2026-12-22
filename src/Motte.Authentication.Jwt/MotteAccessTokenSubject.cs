namespace Motte.Authentication.Jwt;

/// <summary>
/// Identity-neutral subject data carried into a signed access token.
/// </summary>
/// <param name="UserId">Account identifier written as the subject claim.</param>
/// <param name="UserName">Account name written as the name claim.</param>
/// <param name="SecurityStamp">Credential state stamp carried so refresh can detect revocation.</param>
/// <param name="TenantId">Tenant claim, or <see langword="null"/> for the host scope.</param>
/// <param name="RoleNames">Role names written as role claims.</param>
public sealed record MotteAccessTokenSubject(
    long UserId,
    string UserName,
    string SecurityStamp,
    long? TenantId,
    IReadOnlyList<string> RoleNames);
