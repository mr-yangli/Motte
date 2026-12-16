using QuickSql;
using Motte.Results;

namespace Motte.BlobStoring.QuickSql;

/// <summary>
/// Keeps object metadata in the application's own database, so a row and its tenant are decided by the same
/// machinery the rest of the framework already guards.
/// </summary>
/// <remarks>
/// Reads go through the mapped entity path on purpose: that is where the mandatory tenant filter, the write guard
/// and the audit stamp live. A raw statement here would answer "not found" for a row that exists in another
/// tenant, which is the correct outcome but for a reason this file could not enforce on its own.
/// </remarks>
public sealed class MotteQuickSqlBlobMetadataStore(QuickSqlOrm orm) : IMotteBlobMetadataStore
{
    /// <inheritdoc />
    public async ValueTask<MotteResult<MotteBlobMetadata>> AddAsync(MotteBlobMetadata metadata, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        try
        {
            await orm.Insert(ToRow(metadata)).ExecuteAffrowsAsync(cancellationToken).ConfigureAwait(false);
            return MotteResult<MotteBlobMetadata>.Success(metadata);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return MotteBlobResults.Unavailable<MotteBlobMetadata>("The metadata store refused the write.", exception);
        }
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<MotteBlobMetadata>> FindAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        try
        {
            var row = await orm.Select<MotteBlobRecord>()
                .Where(record => record.Id == id)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            return row is null
                ? MotteBlobResults.NotFound<MotteBlobMetadata>()
                : MotteResult<MotteBlobMetadata>.Success(ToMetadata(row));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return MotteBlobResults.Unavailable<MotteBlobMetadata>("The metadata store could not be read.", exception);
        }
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<bool>> RemoveAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        try
        {
            await orm.Delete<MotteBlobRecord>()
                .Where(record => record.Id == id)
                .ExecuteAffrowsAsync(cancellationToken)
                .ConfigureAwait(false);

            return MotteResult<bool>.Success(true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return MotteBlobResults.Unavailable<bool>("The metadata store refused the delete.", exception);
        }
    }

    static MotteBlobRecord ToRow(MotteBlobMetadata metadata) => new()
    {
        Id = metadata.Id,
        Container = metadata.Container,
        Key = metadata.Key,
        DisplayName = metadata.DisplayName,
        Length = metadata.Length,
        ContentType = metadata.ContentType,
        Sha256 = metadata.Sha256,
        Provider = metadata.Provider,
        CreationTime = metadata.CreationTime,
        CreatorId = metadata.CreatorId,
    };

    static MotteBlobMetadata ToMetadata(MotteBlobRecord row) => new(
        row.Id,
        row.Container,
        row.Key,
        row.DisplayName,
        row.Length,
        row.ContentType,
        row.Sha256,
        row.Provider,
        row.CreationTime,
        row.CreatorId);
}
