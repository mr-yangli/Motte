using Microsoft.AspNetCore.Authorization;

using Motte.Conventions;
using Microsoft.Extensions.DependencyInjection;

namespace Motte.Authorization;

/// <summary>
/// Default grant policy: any permission name becomes a requirement and is decided by stored grants.
/// </summary>
[MotteRegisterServices(ServiceLifetime.Singleton)]
public sealed class MottePermissionGrantPolicy : IMottePermissionGrantPolicy
{
    /// <inheritdoc />
    public AuthorizationPolicy Build(string permissionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permissionName);
        return new AuthorizationPolicyBuilder()
            .AddRequirements(new MottePermissionRequirement([permissionName]))
            .Build();
    }
}
