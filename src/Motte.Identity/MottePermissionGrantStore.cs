using Motte.Authorization;

namespace Motte.Identity;

/// <summary>Reads stored permission grants for the authorization providers.</summary>
/// <remarks>
/// The ambient tenant filter already restricts rows to the current tenant, so the query carries the
/// resources and permission names only.
/// </remarks>
public sealed class MottePermissionGrantStore(MotteIdentityDbContext db) : IPermissionGrantStore
{
    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<PermissionGrantRecord>> FindAsync(
        PermissionGrantQuery query,
        CancellationToken cancellationToken)
    {
        if (query.ResourceIds.Count == 0)
        {
            return [];
        }

        string[] resources = [.. query.ResourceIds];
        var providerName = query.ProviderName;
        if (query.PermissionNames.Count == 0)
        {
            var all = await db.PermissionGrants
                .Where(grant => grant.ProviderName == providerName
                    && resources.Contains(grant.ResourceId))
                .ToListAsync(cancellationToken);
            return ToRecords(all);
        }

        string[] names = [.. query.PermissionNames];
        var rows = await db.PermissionGrants
            .Where(grant => grant.ProviderName == providerName
                && resources.Contains(grant.ResourceId)
                && names.Contains(grant.PermissionName))
            .ToListAsync(cancellationToken);
        return ToRecords(rows);
    }

    static IReadOnlyList<PermissionGrantRecord> ToRecords(IReadOnlyList<MottePermissionGrantRow> rows)
        => [.. rows.Select(static row => new PermissionGrantRecord(row.PermissionName, row.IsGranted))];
}
