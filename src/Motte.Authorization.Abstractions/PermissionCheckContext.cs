using Motte.MultiTenancy;
using Motte.Security;

namespace Motte.Authorization;

/// <summary>Inputs a permission value provider needs to decide a batch of permissions.</summary>
/// <param name="User">Authenticated subject, or <see langword="null"/> for an anonymous request.</param>
/// <param name="Tenant">Ambient tenant, or <see langword="null"/> for the host.</param>
/// <param name="RoleNames">Role names taken from the authenticated identities only.</param>
/// <param name="PermissionNames">
/// Permissions being evaluated in this pass; empty asks the provider for every grant it holds.
/// </param>
public readonly record struct PermissionCheckContext(
    ICurrentUser? User,
    ICurrentTenant? Tenant,
    IReadOnlyList<string> RoleNames,
    IReadOnlyCollection<string> PermissionNames);
