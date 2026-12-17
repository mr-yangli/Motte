using Microsoft.Extensions.Logging;
using Motte.Uow;

namespace Motte.BlobStoring;

/// <summary>
/// Removes a freshly written object if the unit of work that carried its metadata row never commits.
/// </summary>
/// <remarks>
/// <para>
/// Bytes go to the provider before the row exists, and the row insert joins the ambient transaction. Without
/// this participant, a rollback later in the request — the business write that followed failed, or the scope was
/// abandoned without committing — discards the row and leaves an object whose identifier was never stored
/// anywhere. Nobody can list it, authorise against it, or delete it: pure growth.
/// </para>
/// <para>
/// The boundary this cannot cross is a process that dies between the provider write and the commit. There is no
/// transaction spanning a bucket and a database, so the honest answer is a sweep job over unmapped keys, which is
/// a deployment question rather than something this class can promise.
/// </para>
/// </remarks>
sealed class MotteBlobWriteCompensation(
    IMotteBlobProvider provider,
    string container,
    string key,
    ILogger logger) : IMotteUnitOfWorkParticipant
{
    /// <inheritdoc />
    public ValueTask SaveChangesAsync(CancellationToken cancellationToken)
    {
        // The bytes are already at the provider; there is nothing of this participant's to flush.
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask RollbackAsync(CancellationToken cancellationToken)
    {
        try
        {
            var removed = await provider.DeleteAsync(container, key, cancellationToken).ConfigureAwait(false);
            if (removed.IsFailure)
            {
                logger.LogWarning(
                    "The object {Key} written before a rolled back unit of work could not be removed: {Message}. "
                    + "It is unreachable but still occupying space.",
                    key,
                    removed.Error.Message);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Rollback must not fail because cleanup failed: the caller is already handling the real error.
            logger.LogWarning(
                exception,
                "Removing the unreachable object {Key} during rollback threw.",
                key);
        }
    }
}
