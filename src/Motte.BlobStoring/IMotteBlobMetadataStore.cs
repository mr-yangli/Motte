using Motte.Results;

namespace Motte.BlobStoring;

/// <summary>
/// The metadata side of object storage: rows that say which key holds whose bytes.
/// </summary>
/// <remarks>
/// One store per host, so this is a plain single-service contract — deliberately not a collection contract,
/// which would make the scan register it as <c>IEnumerable&lt;IMotteBlobMetadataStore&gt;</c> and leave the
/// storage service with nothing to resolve. Tenant isolation belongs to the store's persistence path (an
/// <c>ITenantEntity</c> here), which is why the contract has no tenant parameter: a caller that could name a
/// tenant could name someone else's.
/// </remarks>
public interface IMotteBlobMetadataStore
{
    /// <summary>Records a completed write.</summary>
    ValueTask<MotteResult<MotteBlobMetadata>> AddAsync(MotteBlobMetadata metadata, CancellationToken cancellationToken);

    /// <summary>Reads a row by identifier within the current tenant scope.</summary>
    ValueTask<MotteResult<MotteBlobMetadata>> FindAsync(string id, CancellationToken cancellationToken);

    /// <summary>Removes the row after the bytes are gone.</summary>
    ValueTask<MotteResult<bool>> RemoveAsync(string id, CancellationToken cancellationToken);
}
