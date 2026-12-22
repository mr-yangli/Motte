namespace Motte.Authorization;

/// <summary>Reads stored permission grants, implemented by the identity persistence layer.</summary>
/// <remarks>
/// A permission check resolves every grant the subject holds, so an empty
/// <see cref="PermissionGrantQuery.PermissionNames"/> means "all permissions" for the queried resources.
/// Keeping the contract here lets identity supply the data without referencing the policy engine.
/// </remarks>
public interface IPermissionGrantStore
{
    /// <summary>Finds the grants that apply to the queried resources.</summary>
    ValueTask<IReadOnlyList<PermissionGrantRecord>> FindAsync(
        PermissionGrantQuery query,
        CancellationToken cancellationToken);
}
