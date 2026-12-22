using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Extensions.DependencyInjection;
using QuickSql;
using QuickSql.Query;
using Motte.Data;
using Motte.QuickSql;
using Motte.Id;
using Motte.Results;

namespace Motte.Core.Tests;

/// <summary>Account-shaped entity used by framework tests so they no longer depend on a hosted identity module.</summary>
[Table("AuditUser")]
sealed class AuditUser : IEntity<long>, IFullAudited, ITenantEntity
{
    [Key]
    public long Id { get; set; }

    public long? TenantId { get; set; }

    public string UserName { get; set; } = "";

    public string NormalizedUserName { get; set; } = "";

    public string PasswordHash { get; set; } = "";

    public string SecurityStamp { get; set; } = "";

    public string ConcurrencyStamp { get; set; } = "";

    public int AccessFailedCount { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime? DeletedAt { get; set; }

    public DateTime CreationTime { get; set; }

    public string? CreatorId { get; set; }

    public DateTime? ModificationTime { get; set; }

    public string? ModifierId { get; set; }
}

/// <summary>Minimal tracked account operations that reproduce the audit and unit-of-work shapes tests need.</summary>
sealed class TestUserManager(TestDataDbContext db, IMotteIdGenerator ids)
{
    public async Task<MotteResult<AuditUser>> CreateAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default)
    {
        var user = new AuditUser
        {
            Id = ids.NextId(),
            UserName = userName.Trim(),
            NormalizedUserName = userName.Trim().ToUpperInvariant(),
            PasswordHash = "hash:" + password,
            SecurityStamp = Stamp(),
            ConcurrencyStamp = Stamp(),
        };
        db.AuditUsers.Add(user);
        await db.SaveChangesAsync(cancellationToken);
        return MotteResult<AuditUser>.Success(user);
    }

    public async Task<MotteResult<AuditUser>> ValidateCredentialsAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default)
    {
        var normalized = userName.Trim().ToUpperInvariant();
        var user = (await db.AuditUsers
            .Where(candidate => candidate.NormalizedUserName == normalized)
            .ToListAsync(cancellationToken))
            .SingleOrDefault();
        if (user is null || user.PasswordHash != "hash:" + password)
        {
            if (user is not null)
            {
                user.AccessFailedCount++;
                await db.SaveChangesAsync(cancellationToken);
            }

            return MotteResult<AuditUser>.Failure(
                new MotteError("Identity.InvalidCredentials", "The supplied credentials are not valid."));
        }

        return MotteResult<AuditUser>.Success(user);
    }

    public async Task<MotteResult> ChangePasswordAsync(
        long id,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        var user = (await db.AuditUsers
            .Where(candidate => candidate.Id == id)
            .ToListAsync(cancellationToken))
            .SingleOrDefault();
        if (user is null || user.PasswordHash != "hash:" + currentPassword)
        {
            return MotteResult.Failure(
                new MotteError("Identity.InvalidCurrentPassword", "The current password is not valid."));
        }

        user.PasswordHash = "hash:" + newPassword;
        user.SecurityStamp = Stamp();
        user.ConcurrencyStamp = Stamp();
        await db.SaveChangesAsync(cancellationToken);
        return MotteResult.Success();
    }

    public async Task<AuditUser?> FindByNameAsync(
        string userName,
        CancellationToken cancellationToken = default)
    {
        var normalized = userName.Trim().ToUpperInvariant();
        return (await db.AuditUsers.AsNoTracking()
            .Where(candidate => candidate.NormalizedUserName == normalized)
            .ToListAsync(cancellationToken))
            .SingleOrDefault();
    }

    public async Task<AuditUser?> FindByIdAsync(
        long id,
        CancellationToken cancellationToken = default)
        => (await db.AuditUsers.AsNoTracking()
            .Where(candidate => candidate.Id == id)
            .ToListAsync(cancellationToken))
            .SingleOrDefault();

    static string Stamp() => Guid.NewGuid().ToString("N");
}

static class TestAuditUserServices
{
    public static IServiceCollection AddAuditUserServices(this IServiceCollection services)
    {
        services.AddSingleton<IQuickSqlSchemaContributor, TestDocSchemaContributor>();
        services.AddScoped<TestDataDbContext>();
        services.AddScoped<TestUserManager>();
        return services;
    }
}
