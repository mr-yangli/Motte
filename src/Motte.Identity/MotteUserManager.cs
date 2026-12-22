using Microsoft.Extensions.Options;
using Motte.Authorization;
using Motte.Id;
using Motte.MultiTenancy;
using Motte.Results;

namespace Motte.Identity;

/// <inheritdoc />
public sealed class MotteUserManager(
    MotteIdentityDbContext db,
    IOptions<MotteIdentityOptions> options,
    IMottePasswordHasher hasher,
    IMottePasswordPolicy policy,
    IMotteIdGenerator ids,
    ICurrentTenant currentTenant,
    TimeProvider clock,
    IMottePermissionCacheInvalidator cache) : IMotteUserManager
{
    /// <inheritdoc />
    public async ValueTask<MotteResult<MotteUser>> CreateAsync(
        string userName,
        string password,
        string? email = null,
        string? displayName = null,
        CancellationToken cancellationToken = default)
    {
        var name = RequireName(userName);
        if (name is null)
        {
            return MotteResult<MotteUser>.Failure(new MotteError("Identity.UserNameInvalid", "A user name is required."));
        }

        if (policy.Validate(password) is { } policyFailure)
        {
            return MotteResult<MotteUser>.Failure(new MotteError("Identity.PasswordRejected", policyFailure));
        }

        var normalized = MotteIdentityText.Normalize(name);
        if (await FindNormalizedAsync(normalized, cancellationToken) is not null)
        {
            return MotteResult<MotteUser>.Failure(
                new MotteError("Identity.UserNameAlreadyExists", "That user name is already taken."));
        }

        var user = new MotteUser
        {
            Id = ids.NextId(),
            OwnerKey = MotteUser.BuildOwnerKey(currentTenant.Id),
            UserName = name,
            NormalizedUserName = normalized,
            Email = Trim(email),
            DisplayName = Trim(displayName),
            PasswordHash = hasher.Hash(password!),
            SecurityStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize),
            ConcurrencyStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize),
            IsEnabled = true,
        };

        db.Users.Add(user);
        var saved = await SaveUniqueAsync(user, normalized, cancellationToken);
        return saved ? MotteResult<MotteUser>.Success(user) : DuplicateName();
    }

    /// <inheritdoc />
    public async ValueTask<MotteUser?> FindByIdAsync(long id, CancellationToken cancellationToken = default)
        => await db.Users.Where(user => user.Id == id).FirstOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public async ValueTask<MotteUser?> FindByNameAsync(string userName, CancellationToken cancellationToken = default)
        => await FindNormalizedAsync(MotteIdentityText.Normalize(RequireName(userName) ?? string.Empty), cancellationToken);

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<MotteUser>> ListAsync(
        int take,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        var users = await db.Users
            .OrderBy(static user => user.NormalizedUserName)
            .Take(take)
            .ToListAsync(cancellationToken);
        return users;
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<MotteUser>> ValidateCredentialsAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default)
    {
        var name = RequireName(userName);
        if (name is null || string.IsNullOrEmpty(password))
        {
            return InvalidCredentials();
        }

        var user = await FindNormalizedAsync(MotteIdentityText.Normalize(name), cancellationToken);
        if (user is null)
        {
            // Burn the same work a real verification would, otherwise a missing account answers in
            // milliseconds and the endpoint becomes an account enumerator. The result is discarded: the
            // caller gets the same error code either way.
            _ = hasher.Verify(password, hasher.DummyHash);
            return InvalidCredentials();
        }

        // The password is checked first, on every existing account, for two reasons. A branch that answers
        // "locked" or "disabled" before verifying is an account enumerator (a wrong guess plus a distinct
        // status proves the name exists), and a branch that returns without hashing answers in milliseconds
        // while an ordinary guess costs the full work factor, which enumerates by timing as well. The
        // account's own state is therefore reported only to a caller who produced the right password —
        // which is exactly the caller that needs to hear it.
        var verified = hasher.Verify(password, user.PasswordHash);
        var isLockedOut = user.IsLockedOut(clock.GetUtcNow().UtcDateTime);
        if (verified == MottePasswordVerifyResult.Failure)
        {
            // A locked account stops accumulating failures. Counting them would let the same guesses that
            // are refused keep pushing the lockout forward, turning a bounded penalty into a permanent one.
            if (!isLockedOut)
            {
                await RecordFailedAccessAsync(user, cancellationToken);
            }

            return InvalidCredentials();
        }

        if (isLockedOut)
        {
            return MotteResult<MotteUser>.Failure(
                new MotteError("Identity.LockedOut", "This account is temporarily locked."));
        }

        if (!user.IsEnabled)
        {
            return MotteResult<MotteUser>.Failure(
                new MotteError("Identity.Disabled", "This account is disabled."));
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (verified == MottePasswordVerifyResult.SuccessNeedsRehash)
        {
            // Raising the configured work factor only protects accounts that sign in again.
            user.PasswordHash = hasher.Hash(password);
        }

        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        user.LastLoginAt = now;
        user.ConcurrencyStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        await db.SaveChangesAsync(cancellationToken);
        return MotteResult<MotteUser>.Success(user);
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult> ChangePasswordAsync(
        long userId,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        var user = await db.Users.Where(candidate => candidate.Id == userId).FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        // This endpoint verifies a password, so it is a guessing surface just like sign-in, and the same
        // ordering applies: the current password is checked before the account's state is mentioned, or a
        // locked or disabled account answers "this id exists" to anyone who tries it.
        var verified = hasher.Verify(currentPassword, user.PasswordHash);
        var isLockedOut = user.IsLockedOut(clock.GetUtcNow().UtcDateTime);
        if (verified == MottePasswordVerifyResult.Failure)
        {
            if (!isLockedOut)
            {
                await RecordFailedAccessAsync(user, cancellationToken);
            }

            return MotteResult.Failure(
                new MotteError("Identity.InvalidCurrentPassword", "The current password is incorrect."));
        }

        if (isLockedOut)
        {
            return MotteResult.Failure(new MotteError("Identity.LockedOut", "This account is temporarily locked."));
        }

        if (!user.IsEnabled)
        {
            return MotteResult.Failure(new MotteError("Identity.Disabled", "This account is disabled."));
        }

        if (policy.Validate(newPassword) is { } policyFailure)
        {
            return MotteResult.Failure(new MotteError("Identity.PasswordRejected", policyFailure));
        }

        user.PasswordHash = hasher.Hash(newPassword);

        // A password change must end other sessions, and the stamp is what refresh checks against.
        user.SecurityStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        user.ConcurrencyStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        await db.SaveChangesAsync(cancellationToken);
        return MotteResult.Success();
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult> SetEnabledAsync(
        long userId,
        bool isEnabled,
        CancellationToken cancellationToken = default)
    {
        var user = await db.Users.Where(candidate => candidate.Id == userId).FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        if (user.IsEnabled == isEnabled)
        {
            return MotteResult.Success();
        }

        user.IsEnabled = isEnabled;
        if (!isEnabled)
        {
            user.SecurityStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        }

        user.ConcurrencyStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        await db.SaveChangesAsync(cancellationToken);
        if (!isEnabled)
        {
            // A stamp rotation ends sessions, but the effective permission set is cached per subject and
            // outlives the stamp; disabling must drop it, not wait for the entry to expire.
            await InvalidateSubjectAsync(userId, cancellationToken);
        }

        return MotteResult.Success();
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult> UpdateAsync(
        long userId,
        string userName,
        string? email,
        string? displayName,
        string? note,
        bool isEnabled,
        CancellationToken cancellationToken = default)
    {
        var name = RequireName(userName);
        if (name is null)
        {
            return MotteResult.Failure(
                new MotteError("Identity.UserNameInvalid", "A user name of at most 64 characters is required."));
        }

        var user = await db.Users.Where(candidate => candidate.Id == userId).FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        var normalized = MotteIdentityText.Normalize(name);
        var duplicate = await FindNormalizedAsync(normalized, cancellationToken);
        if (duplicate is not null && duplicate.Id != userId)
        {
            return MotteResult.Failure(DuplicateName().Error);
        }

        var wasEnabled = user.IsEnabled;
        user.UserName = name;
        user.NormalizedUserName = normalized;
        user.Email = Trim(email);
        user.DisplayName = Trim(displayName);
        user.Note = Trim(note);
        user.IsEnabled = isEnabled;
        if (wasEnabled && !isEnabled)
        {
            user.SecurityStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        }

        user.ConcurrencyStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var owner = await FindNormalizedAsync(normalized, cancellationToken);
            if (owner is null || owner.Id == user.Id)
            {
                throw;
            }

            return MotteResult.Failure(DuplicateName().Error);
        }

        if (wasEnabled && !isEnabled)
        {
            await InvalidateSubjectAsync(userId, cancellationToken);
        }

        return MotteResult.Success();
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult> SetRolesAsync(
        long userId,
        IReadOnlyCollection<string> roleNames,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roleNames);
        var user = await db.Users.Where(candidate => candidate.Id == userId).FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        var requestedNames = new List<string>();
        var requestedNormalized = new HashSet<string>(StringComparer.Ordinal);
        foreach (var roleName in roleNames)
        {
            if (string.IsNullOrWhiteSpace(roleName) || roleName.Trim().Length > 64)
            {
                return MotteResult.Failure(
                    new MotteError("Identity.RoleNameInvalid", "A role name of at most 64 characters is required."));
            }

            var normalized = MotteIdentityText.Normalize(roleName);
            if (requestedNormalized.Add(normalized))
            {
                requestedNames.Add(roleName.Trim());
            }
        }

        var allRoles = await db.Roles.ToListAsync(cancellationToken);
        var byNormalized = new Dictionary<string, MotteRole>(StringComparer.Ordinal);
        foreach (var role in allRoles)
        {
            byNormalized[role.NormalizedName] = role;
        }

        var targetRoleIds = new HashSet<long>();
        foreach (var normalized in requestedNormalized)
        {
            if (!byNormalized.TryGetValue(normalized, out var role))
            {
                return MotteResult.Failure(
                    new MotteError("Identity.RoleNotFound", $"Role '{normalized}' was not found in this scope."));
            }

            targetRoleIds.Add(role.Id);
        }

        var memberships = await db.UserRoles
            .Where(membership => membership.UserId == userId)
            .ToListAsync(cancellationToken);
        var existingRoleIds = memberships.Select(static membership => membership.RoleId).ToHashSet();
        var changed = false;

        foreach (var membership in memberships)
        {
            if (!targetRoleIds.Contains(membership.RoleId))
            {
                db.UserRoles.Remove(membership);
                changed = true;
            }
        }

        foreach (var roleId in targetRoleIds)
        {
            if (existingRoleIds.Contains(roleId))
            {
                continue;
            }

            db.UserRoles.Add(new MotteUserRole
            {
                Id = ids.NextId(),
                OwnerKey = user.OwnerKey,
                UserId = userId,
                RoleId = roleId,
            });
            changed = true;
        }

        if (!changed)
        {
            return MotteResult.Success();
        }

        // Membership is a permission fact, so the stamp changes and refresh sees it.
        user.SecurityStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        user.ConcurrencyStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        await db.SaveChangesAsync(cancellationToken);
        await InvalidateSubjectAsync(userId, cancellationToken);
        return MotteResult.Success();
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult> ResetPasswordAsync(
        long userId,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        if (policy.Validate(newPassword) is { } policyFailure)
        {
            return MotteResult.Failure(new MotteError("Identity.PasswordRejected", policyFailure));
        }

        var user = await db.Users.Where(candidate => candidate.Id == userId).FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        user.PasswordHash = hasher.Hash(newPassword);
        user.SecurityStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        user.ConcurrencyStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        await db.SaveChangesAsync(cancellationToken);
        await InvalidateSubjectAsync(userId, cancellationToken);
        return MotteResult.Success();
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult> SetLockoutEndAsync(
        long userId,
        DateTime? lockoutEndUtc,
        CancellationToken cancellationToken = default)
    {
        var user = await db.Users.Where(candidate => candidate.Id == userId).FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        user.LockoutEnd = lockoutEndUtc;
        if (lockoutEndUtc is null)
        {
            user.AccessFailedCount = 0;
        }

        user.ConcurrencyStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        await db.SaveChangesAsync(cancellationToken);
        return MotteResult.Success();
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<string>> RenewSecurityStampAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        var user = await db.Users.Where(candidate => candidate.Id == userId).FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return MotteResult<string>.Failure(
                new MotteError("Identity.UserNotFound", "The account was not found in this scope."));
        }

        user.SecurityStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        user.ConcurrencyStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        await db.SaveChangesAsync(cancellationToken);
        return MotteResult<string>.Success(user.SecurityStamp);
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult> DeleteAsync(long userId, CancellationToken cancellationToken = default)
    {
        var user = await db.Users.Where(candidate => candidate.Id == userId).FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        var subject = userId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var grants = await db.PermissionGrants
            .Where(grant => grant.ProviderName == MottePermissionProviders.User && grant.ResourceId == subject)
            .ToListAsync(cancellationToken);
        foreach (var grant in grants)
        {
            db.PermissionGrants.Remove(grant);
        }

        // Soft delete keeps the row, so the unique (OwnerKey, NormalizedUserName) index would keep the
        // name taken forever. Park the normalized key on a per-row tombstone before the delete.
        user.NormalizedUserName = MotteIdentityText.DeletedNormalizedName(userId);
        await db.SaveChangesAsync(cancellationToken);
        db.Users.Remove(user);
        user.ConcurrencyStamp = MotteIdentityText.RandomToken(options.Value.PasswordSaltSize);
        await db.SaveChangesAsync(cancellationToken);
        await InvalidateSubjectAsync(userId, cancellationToken);
        return MotteResult.Success();
    }

    ValueTask InvalidateSubjectAsync(long userId, CancellationToken cancellationToken)
        => cache.InvalidateUserAsync(
            userId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            cancellationToken);

    async Task RecordFailedAccessAsync(MotteUser user, CancellationToken cancellationToken)
    {
        var settings = options.Value;

        // Tracked, not a set-based increment: the audit sink observes entity writes, and a
        // failed sign-in is exactly the event a security review expects to find in the audit table.
        for (var attempt = 0; ; attempt++)
        {
            if (CountFailure(user, clock.GetUtcNow().UtcDateTime, settings))
            {
                return;
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (global::QuickSql.DbUpdateConcurrencyException) when (attempt < MaximumConflictRetries)
            {
                // Another guess recorded itself first. The session still holds the copy it read, and a write
                // compares against the stamp in that copy's snapshot, so writing the same instance again
                // loses the same way — the exception's DatabaseValues names the token columns only, never
                // the counter. The row is therefore read again: the fresh copy carries the count the other
                // writer committed, and its snapshot names the stamp the next write has to match.
                var userId = user.Id;
                db.Users.Entry(user).State = global::QuickSql.Tracking.EntityState.Detached;
                var fresh = await db.Users.Where(candidate => candidate.Id == userId).FirstOrDefaultAsync(cancellationToken);
                if (fresh is null)
                {
                    // Deleted, or no longer inside the tenant filter, while the guess was being checked.
                    return;
                }

                user = fresh;
            }
        }
    }

    const int MaximumConflictRetries = 16;

    /// <summary>Applies one failure to the copy in hand, stamping it for the write.</summary>
    /// <returns>Whether there is nothing to record, because the account is already locked.</returns>
    static bool CountFailure(MotteUser user, DateTime now, MotteIdentityOptions settings)
    {
        if (user.IsLockedOut(now))
        {
            // A locked account stops accumulating failures. Counting them would let the same guesses that
            // are refused keep pushing the lockout forward, turning a bounded penalty into a permanent one.
            return true;
        }

        if (user.LockoutEnd is { } expiry && expiry <= now)
        {
            // The penalty window has passed, so the failures that filled it stop counting. Left alone,
            // the counter stays at the threshold for the life of the account and one guess per window
            // re-locks it indefinitely — a denial of service costing the attacker a single request each
            // window, and the framework deliberately does not rate limit these endpoints.
            user.AccessFailedCount = 0;
            user.LockoutEnd = null;
        }

        user.AccessFailedCount++;
        if (settings.IsLockoutEnabled && user.AccessFailedCount >= settings.MaxFailedAccessAttempts)
        {
            user.LockoutEnd = now.Add(settings.LockoutDuration);
        }

        // Rotated on every recorded failure, not only after a conflict: the stamp is what tells a scope
        // holding an older copy that its copy is older. Left alone, a stale copy compares equal and
        // overwrites the count silently, which is a lockout threshold that a parallel wave walks through.
        user.ConcurrencyStamp = MotteIdentityText.RandomToken(settings.PasswordSaltSize);
        return false;
    }
    async ValueTask<MotteUser?> FindNormalizedAsync(string normalizedUserName, CancellationToken cancellationToken)
        => string.IsNullOrEmpty(normalizedUserName)
            ? null
            : await db.Users.Where(candidate => candidate.NormalizedUserName == normalizedUserName)
                .FirstOrDefaultAsync(cancellationToken);

    async ValueTask<bool> SaveUniqueAsync(MotteUser user, string normalized, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Two concurrent signups can pass the pre-check; the unique index decides, and the loser
            // receives the same friendly failure rather than a database error.
            if (await FindNormalizedAsync(normalized, cancellationToken) is null)
            {
                throw;
            }

            return false;
        }
    }

    static MotteResult<MotteUser> DuplicateName()
        => MotteResult<MotteUser>.Failure(
            new MotteError("Identity.UserNameAlreadyExists", "That user name is already taken."));

    static MotteResult<MotteUser> InvalidCredentials()
        => MotteResult<MotteUser>.Failure(
            new MotteError("Identity.InvalidCredentials", "User name or password is incorrect."));

    static MotteResult NotFound()
        => MotteResult.Failure(new MotteError("Identity.UserNotFound", "The account was not found in this scope."));

    static string? RequireName(string userName)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return null;
        }

        var trimmed = userName.Trim();
        return trimmed.Length > 64 ? null : trimmed;
    }

    static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
