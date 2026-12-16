using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using QuickSql.Metadata;
using Motte.Data;

namespace Motte.BlobStoring.QuickSql;

/// <summary>
/// The row that makes a stored object addressable and owned. Bytes live in the provider; this is what authorisation
/// and cleanup read.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="ITenantEntity"/> is the isolation mechanism: the mandatory filter hides another tenant's row, and the
/// width of <c>Id</c> is repeated on <see cref="QuickColumnAttribute"/> because that is the path the primary-key DDL
/// reads — <c>[MaxLength]</c> alone produced a TEXT key that MySQL refuses as a primary key.
/// </para>
/// <para>
/// The table name is short on purpose: QuickSql names indexes <c>IX_&lt;table&gt;_&lt;column&gt;</c>, and the whole
/// family of generated names stays inside MySQL's and PostgreSQL's caps (guarded by <c>MotteSchemaNamingTests</c>).
/// </para>
/// </remarks>
[Table("MotteBlob")]
[Index(nameof(CreationTime))]
[Index(nameof(Provider))]
public sealed class MotteBlobRecord : IEntity<string>, ITenantEntity, ICreationAudited
{
    /// <inheritdoc />
    [Key]
    [MaxLength(32)]
    [QuickColumn(Length = 32)]
    public string Id { get; set; } = string.Empty;

    /// <summary>Logical bucket the object was stored under.</summary>
    [MaxLength(32)]
    [QuickColumn(Length = 32)]
    public string Container { get; set; } = string.Empty;

    /// <summary>Provider-side key. Server generated, never accepted from a caller.</summary>
    [MaxLength(1024)]
    [QuickColumn(Length = 1024)]
    public string Key { get; set; } = string.Empty;

    /// <summary>Name a download should offer.</summary>
    [MaxLength(240)]
    [QuickColumn(Length = 240)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Bytes the provider accepted.</summary>
    public long Length { get; set; }

    /// <summary>Content type recorded at write time.</summary>
    [MaxLength(128)]
    public string? ContentType { get; set; }

    /// <summary>Hex SHA-256 of the payload.</summary>
    [MaxLength(64)]
    [QuickColumn(Length = 64)]
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>Which provider holds the bytes, so a host can run more than one.</summary>
    [MaxLength(32)]
    [QuickColumn(Length = 32)]
    public string Provider { get; set; } = string.Empty;

    /// <inheritdoc />
    public DateTime CreationTime { get; set; }

    /// <inheritdoc />
    [MaxLength(64)]
    [QuickColumn(Length = 64)]
    public string? CreatorId { get; set; }

    /// <inheritdoc />
    public long? TenantId { get; set; }
}
