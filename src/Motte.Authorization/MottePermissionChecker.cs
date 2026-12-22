using Motte.MultiTenancy;
using Motte.Security;

namespace Motte.Authorization;

/// <summary>
/// Resolves what the ambient subject may do from the registered permission value providers.
/// </summary>
/// <remarks>
/// <para>
/// Permission names are not predeclared: every grant stored for the subject is resolved, and a name that
/// no provider granted (including a typo in a policy) is denied. Failing closed keeps an unknown name from
/// turning into access without requiring a code-side catalog.
/// </para>
/// <para>
/// The checker is scoped and remembers the resolved set for its scope, so repeated questions in one request
/// cost one cache lookup instead of two per question. The memory is keyed on
/// <see cref="MottePermissionInvalidation"/>, which every invalidator counts, so a grant change anywhere
/// makes the next question resolve again.
/// </para>
/// </remarks>
public sealed class MottePermissionChecker(
    IEnumerable<IPermissionValueProvider> providers,
    ICurrentUser currentUser,
    ICurrentTenant currentTenant,
    IMottePermissionCache cache) : IMottePermissionChecker
{
    readonly IPermissionValueProvider[] _providers = [.. providers];

    /// <inheritdoc />
    public ValueTask<bool> IsGrantedAsync(string name, CancellationToken cancellationToken = default)
        => EvaluateAsync([name], requireAll: false, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<string, bool>> IsGrantedAsync(
        IReadOnlyCollection<string> names,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);
        var granted = await GetGrantedSetAsync(cancellationToken);
        var results = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            results[name] = granted.Contains(name);
        }

        return results;
    }

    /// <inheritdoc />
    public ValueTask<bool> IsGrantedAnyAsync(
        IReadOnlyCollection<string> names,
        CancellationToken cancellationToken = default)
        => EvaluateAsync(names, requireAll: false, cancellationToken);

    async ValueTask<bool> EvaluateAsync(
        IReadOnlyCollection<string> names,
        bool requireAll,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 0)
        {
            return requireAll;
        }

        var granted = await GetGrantedSetAsync(cancellationToken);
        foreach (var name in names)
        {
            if (granted.Contains(name) != requireAll)
            {
                return !requireAll;
            }
        }

        return requireAll;
    }

    async ValueTask<HashSet<string>> GetGrantedSetAsync(CancellationToken cancellationToken)
    {
        var userId = currentUser.IsAuthenticated ? currentUser.Id : null;
        var tenantId = currentTenant.Id;

        // An authenticated subject with no identifier must not reach the shared cache: the key without a
        // user segment is the anonymous one, so whatever its providers granted would answer every anonymous
        // caller in that tenant until the epoch moved, and no per-user invalidation could reach it again.
        // The framework's own issuer always writes a subject, so this is a host-supplied token's shape; the
        // answer for it is an uncached evaluation, never a misfiled cached one.
        var cacheable = !currentUser.IsAuthenticated || userId is not null;

        // One request asks several questions (the endpoint policy, then a check inside the service), and
        // each one used to cost two cache round trips. The answer is therefore kept for the scope, keyed on
        // the invalidation count: a grant written during the request, by this scope or any other, makes the
        // very next question resolve again instead of repeating the old answer. The count is read before
        // the answer exists, so a change that lands while it is being computed is caught by the next one.
        var mark = MottePermissionInvalidation.Current;
        if (_remembered is not null
            && _rememberedMark == mark
            && _rememberedTenantId == tenantId
            && string.Equals(_rememberedUserId, userId, StringComparison.Ordinal))
        {
            return _remembered;
        }

        // The state token is read once and reused for the write below, so a revocation that lands while the
        // evaluation is running cannot be undone by the answer computed against the old state. It carries
        // both counters — the tenant's epoch and this subject's generation — because either can move alone.
        long cacheState = 0;
        if (cacheable)
        {
            cacheState = await cache.GetStateAsync(tenantId, userId, cancellationToken);
            var cached = await cache.GetAsync(tenantId, userId, cacheState, cancellationToken);
            if (cached is not null)
            {
                return Remember(cached, tenantId, userId, mark);
            }
        }

        // Every grant the subject holds is resolved once, so the cached answer does not depend on which
        // names an individual request happened to ask about.
        var granted = new HashSet<string>(StringComparer.Ordinal);
        if (_providers.Length > 0)
        {
            var context = new PermissionCheckContext(
                currentUser,
                currentTenant,
                MotteRoleNames.Read(currentUser),
                []);

            // Two passes, then subtract. Applying the states in provider order made a denial only absolute
            // when the denying provider happened to run last, which is registration order — and with the
            // convention scan ordering by type name, a host-added provider can now easily land after the
            // user provider and silently re-grant what a per-user denial removed.
            var denied = new HashSet<string>(StringComparer.Ordinal);
            foreach (var provider in _providers)
            {
                var states = await provider.CheckAsync(context, cancellationToken);
                foreach (var state in states)
                {
                    switch (state.Value)
                    {
                        case PermissionGrantState.Granted:
                            granted.Add(state.Key);
                            break;
                        case PermissionGrantState.Denied:
                            denied.Add(state.Key);
                            break;
                    }
                }
            }

            granted.ExceptWith(denied);
        }

        if (cacheable)
        {
            await cache.SetAsync(tenantId, userId, cacheState, granted, cancellationToken);
        }

        return Remember(granted, tenantId, userId, mark);
    }

    HashSet<string> Remember(HashSet<string> granted, long? tenantId, string? userId, long mark)
    {
        _remembered = granted;
        _rememberedTenantId = tenantId;
        _rememberedUserId = userId;
        _rememberedMark = mark;
        return granted;
    }

    // The set is shared with the cache and must stay read-only, which is the contract of IMottePermissionCache.
    HashSet<string>? _remembered;
    long? _rememberedTenantId;
    string? _rememberedUserId;
    long _rememberedMark = -1;
}
