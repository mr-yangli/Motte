namespace Motte.MultiTenancy;

/// <summary>
/// Read-only access to the ambient tenant stored in the current execution flow.
/// </summary>
/// <remarks>
/// Used by the domain entity base constructor so newly created tenant entities carry the active tenant
/// before persistence. Runtime code should still depend on <see cref="ICurrentTenant"/> instead.
/// </remarks>
public static class CurrentTenantAccessor
{
    /// <summary>Gets the ambient tenant identifier, or <see langword="null"/> for the host scope.</summary>
    public static long? CurrentId => CurrentTenant.AmbientId;
}
