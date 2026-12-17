using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Motte.Uow;
using Motte.Results;
using Motte.Security;

namespace Motte.BlobStoring;

/// <summary>
/// The default <see cref="IMotteBlobStorage"/>: container resolution, key generation, provider choice,
/// authorisation and the metadata row, in that order.
/// </summary>
/// <remarks>
/// <para>
/// Bytes go to the provider first, then the row. A provider failure therefore leaves nothing behind, and a row
/// failure triggers a best-effort delete — an orphan nobody can name is still disk nobody accounted for.
/// </para>
/// <para>
/// Authorisation is evaluated against the metadata row, never against the key, and an evaluator set that all
/// abstain means refusal. A missing row and a row the caller may not touch answer identically; a store that
/// could not be reached does not, because an outage reported as "deleted" invites callers to act on it.
/// </para>
/// </remarks>
public sealed class MotteBlobStorage(
    IOptions<MotteBlobStoringOptions> options,
    IEnumerable<IMotteBlobProvider> providers,
    IMotteBlobMetadataStore metadata,
    IEnumerable<IMotteBlobGrantEvaluator> evaluators,
    IMotteUnitOfWorkManager unitOfWorkManager,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    ILogger<MotteBlobStorage> logger) : IMotteBlobStorage
{
    /// <inheritdoc />
    public MotteBlobCapabilities CapabilitiesFor(string container)
    {
        var target = options.Value.FindContainer(container);
        return Select(target?.Provider ?? options.Value.DefaultProvider).Capabilities;
    }

    IMotteBlobProvider Select(string name)
    {
        foreach (var provider in providers)
        {
            if (string.Equals(provider.Name, name, StringComparison.Ordinal))
            {
                return provider;
            }
        }

        throw new InvalidOperationException($"No blob provider named '{name}' is registered.");
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<MotteBlobMetadata>> SaveAsync(
        string container, MotteBlobWriteRequest write, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(write.Stream);

        var target = options.Value.FindContainer(container);
        if (target is null)
        {
            return MotteBlobResults.Failure<MotteBlobMetadata>(
                MotteBlobErrorCodes.UnknownContainer, $"Container '{container}' is not configured.");
        }

        var (key, error) = MotteBlobKey.Build(container, write.DisplayName, timeProvider.GetUtcNow());
        if (key is null)
        {
            return MotteBlobResults.Failure<MotteBlobMetadata>(error!, "The object name could not be made safe to store.");
        }

        var ceiling = options.Value.ResolveMaxBytes(target);
        if (write.DeclaredLength > ceiling)
        {
            return MotteBlobResults.Failure<MotteBlobMetadata>(
                MotteBlobErrorCodes.TooLarge, "The object is larger than this container allows.");
        }

        var provider = Select(target.Provider ?? options.Value.DefaultProvider);
        await using var payload = new MotteBlobDigestingStream(write.Stream, ceiling);

        MotteResult<MotteBlobStored> stored;
        try
        {
            stored = await provider.WriteAsync(container, key, payload, payload.BytesRead, cancellationToken).ConfigureAwait(false);
        }
        catch (MotteBlobSizeExceededException exception)
        {
            return MotteBlobResults.Failure<MotteBlobMetadata>(MotteBlobErrorCodes.TooLarge, exception.Message);
        }

        if (stored.IsFailure)
        {
            return MotteResult<MotteBlobMetadata>.Failure(stored.Error);
        }

        if (stored.Value.Length != payload.BytesRead)
        {
            await provider.DeleteAsync(container, key, CancellationToken.None).ConfigureAwait(false);
            return MotteBlobResults.Failure<MotteBlobMetadata>(
                MotteBlobErrorCodes.Drift, "The provider stored a different number of bytes than it was given.");
        }

        // The row about to be written joins the ambient unit of work, so the bytes need a rollback path of
        // their own: without one, a business failure later in the request discards the row and leaves an
        // object nobody can name. Outside a unit of work there is nothing to compensate against.
        var ambient = unitOfWorkManager.Current;
        if (ambient is not null)
        {
            ambient.Enlist(new MotteBlobWriteCompensation(provider, container, key, logger));
        }

        var record = new MotteBlobMetadata(
            Guid.NewGuid().ToString("N"),
            container,
            key,
            write.DisplayName,
            payload.BytesRead,
            write.ContentType,
            payload.Sha256Hex,
            provider.Name,
            timeProvider.GetUtcNow().UtcDateTime,
            currentUser.Id);

        var added = await metadata.AddAsync(record, cancellationToken).ConfigureAwait(false);
        if (added.IsFailure)
        {
            await provider.DeleteAsync(container, key, CancellationToken.None).ConfigureAwait(false);
        }

        return added;
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<MotteBlobMetadata>> FindAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var (record, failure) = await ReadAsync(id, MotteBlobAccess.Read, cancellationToken).ConfigureAwait(false);
        return record is null
            ? MotteResult<MotteBlobMetadata>.Failure(failure!)
            : MotteResult<MotteBlobMetadata>.Success(record);
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<MotteBlobContent>> OpenAsync(string id, CancellationToken cancellationToken = default)
    {
        var (record, failure) = await ReadAsync(id, MotteBlobAccess.Read, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return MotteResult<MotteBlobContent>.Failure(failure!);
        }

        var stream = await Select(record.Provider).OpenAsync(record.Container, record.Key, cancellationToken).ConfigureAwait(false);
        return stream.IsFailure
            ? MotteResult<MotteBlobContent>.Failure(stream.Error)
            : MotteResult<MotteBlobContent>.Success(new MotteBlobContent(record, stream.Value));
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<bool>> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        var (record, failure) = await ReadAsync(id, MotteBlobAccess.Delete, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return MotteResult<bool>.Failure(failure!);
        }

        var removed = await Select(record.Provider).DeleteAsync(record.Container, record.Key, cancellationToken).ConfigureAwait(false);
        if (removed.IsFailure)
        {
            return removed;
        }

        var row = await metadata.RemoveAsync(id, cancellationToken).ConfigureAwait(false);
        return row.IsFailure ? row : MotteResult<bool>.Success(true);
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<string>> CreateReadAccessAsync(string id, TimeSpan lifetime, CancellationToken cancellationToken = default)
    {
        var (record, failure) = await ReadAsync(id, MotteBlobAccess.Share, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return MotteResult<string>.Failure(failure!);
        }

        var provider = Select(record.Provider);
        if (!provider.Capabilities.HasFlag(MotteBlobCapabilities.SignedReadUrls))
        {
            return MotteBlobResults.Failure<string>(
                MotteBlobErrorCodes.Unsupported, $"Provider '{provider.Name}' cannot mint read URLs; proxy the download instead.");
        }

        var container = options.Value.FindContainer(record.Container);
        var ceiling = container is null ? TimeSpan.Zero : options.Value.ResolveMaxSignedUrlLifetime(container);
        if (ceiling <= TimeSpan.Zero || lifetime <= TimeSpan.Zero || lifetime > ceiling)
        {
            return MotteBlobResults.Failure<string>(
                MotteBlobErrorCodes.Unsupported, "This host does not allow a time-limited read URL of that length.");
        }

        return await provider
            .CreateReadAccessAsync(record.Container, record.Key, lifetime, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The row when it exists and the evaluators allow this access. A null row always carries the error to report:
    /// <see cref="MotteBlobErrorCodes.NotFound"/> for absent or refused, or whatever the store itself said.
    /// </summary>
    async ValueTask<(MotteBlobMetadata? Record, MotteError? Error)> ReadAsync(
        string id, MotteBlobAccess access, CancellationToken cancellationToken)
    {
        var found = await metadata.FindAsync(id, cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
        {
            return (null, found.Error.Code == MotteBlobErrorCodes.NotFound
                ? MotteBlobResults.NotFound<MotteBlobMetadata>().Error
                : found.Error);
        }

        return IsAllowed(access, found.Value)
            ? (found.Value, null)
            : (null, MotteBlobResults.NotFound<MotteBlobMetadata>().Error);
    }

    bool IsAllowed(MotteBlobAccess access, MotteBlobMetadata record)
    {
        foreach (var evaluator in evaluators)
        {
            switch (evaluator.Evaluate(access, record, currentUser.Id))
            {
                case MotteBlobGrant.Allow:
                    return true;
                case MotteBlobGrant.Deny:
                    return false;
            }
        }

        return false;
    }
}
