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
            stored = await provider.WriteAsync(container, key, payload, payload.TryGetRemainingLength() ?? -1, cancellationToken);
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
            await provider.DeleteAsync(container, key, CancellationToken.None);
            return MotteBlobResults.Failure<MotteBlobMetadata>(
                MotteBlobErrorCodes.Drift, "The provider stored a different number of bytes than it was given.");
        }

        // The row about to be written joins the ambient unit of work, so the bytes need a rollback path of
        // their own: without one, a business failure later in the request discards the row and leaves an
        // object nobody can name. Only a transactional boundary can take the row back. Without a
        // transaction the insert has committed by the time it returns, and the boundary still calls every
        // participant's rollback on the way out — compensating there deleted the bytes of a row that stayed.
        var ambient = unitOfWorkManager.Current;
        if (ambient is { Options.IsTransactional: true })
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

        var added = await metadata.AddAsync(record, cancellationToken);
        if (added.IsFailure)
        {
            await provider.DeleteAsync(container, key, CancellationToken.None);
        }

        return added;
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<MotteBlobMetadata>> FindAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var (record, failure) = await ReadAsync(id, MotteBlobAccess.Read, cancellationToken);
        return record is null
            ? MotteResult<MotteBlobMetadata>.Failure(failure!)
            : MotteResult<MotteBlobMetadata>.Success(record);
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<MotteBlobContent>> OpenAsync(string id, CancellationToken cancellationToken = default)
    {
        var (record, failure) = await ReadAsync(id, MotteBlobAccess.Read, cancellationToken);
        if (record is null)
        {
            return MotteResult<MotteBlobContent>.Failure(failure!);
        }

        var stream = await Select(record.Provider).OpenAsync(record.Container, record.Key, cancellationToken);
        return stream.IsFailure
            ? MotteResult<MotteBlobContent>.Failure(stream.Error)
            : MotteResult<MotteBlobContent>.Success(new MotteBlobContent(record, stream.Value));
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<bool>> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        var (record, failure) = await ReadAsync(id, MotteBlobAccess.Delete, cancellationToken);
        if (record is null)
        {
            return MotteResult<bool>.Failure(failure!);
        }

        var provider = Select(record.Provider);
        var ambient = unitOfWorkManager.Current;
        if (ambient is { Options.IsTransactional: true })
        {
            // The row's delete joins the ambient transaction, so a rollback later in the request brings
            // the row back. Bytes removed before that stay removed, and the returned row then describes an
            // object that is not there — a row without its bytes, which no sweep for orphans can find. The
            // provider is therefore asked for the bytes only once the row's delete is durable. The
            // callback is registered after the row's delete answered, so a delete that did not happen
            // never costs the object its bytes.
            var removal = await metadata.RemoveAsync(id, cancellationToken);
            if (removal.IsFailure)
            {
                return removal;
            }

            ambient.AddPostCommit(RemoveBytes(provider, record));
            return MotteResult<bool>.Success(true);
        }

        // Nothing to roll back: the row's delete commits as it executes. The bytes go first on purpose, so
        // that a provider refusing to remove them — a file still open for reading on Windows — leaves the
        // row in place and the call retryable, rather than a row gone and bytes nobody can name.
        var removed = await provider.DeleteAsync(record.Container, record.Key, cancellationToken);
        if (removed.IsFailure)
        {
            return removed;
        }

        var row = await metadata.RemoveAsync(id, cancellationToken);
        return row.IsFailure ? row : MotteResult<bool>.Success(true);
    }

    /// <summary>
    /// The post-commit half of a transactional delete. The commit is already durable when it runs, so a
    /// refusal is reported and leaves the object as one more nobody can name — the outcome the write path
    /// documents for the window no transaction can cross — instead of being turned into an error that
    /// would invite a retry of a delete that has happened.
    /// </summary>
    Func<CancellationToken, ValueTask> RemoveBytes(IMotteBlobProvider provider, MotteBlobMetadata record)
        => async cancellationToken =>
        {
            var removed = await provider.DeleteAsync(record.Container, record.Key, cancellationToken);
            if (removed.IsFailure)
            {
                logger?.LogWarning(
                    "The object {Key} outlived its metadata row: the provider would not remove it after the commit: {Message}. "
                    + "It is unreachable but still occupying space.",
                    record.Key,
                    removed.Error.Message);
            }
        };

    /// <inheritdoc />
    public ValueTask<MotteResult<string>> CreateReadAccessAsync(string id, TimeSpan lifetime, CancellationToken cancellationToken = default)
        => CreateReadAccessUrlAsync(id, lifetime, MotteBlobEndpointKind.Default, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<MotteResult<string>> CreateReadAccessUrlAsync(
        string id, TimeSpan lifetime, MotteBlobEndpointKind endpoint, CancellationToken cancellationToken = default)
    {
        var (record, failure) = await ReadAsync(id, MotteBlobAccess.Share, cancellationToken);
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
            .CreateReadAccessUrlAsync(record.Container, record.Key, lifetime, endpoint, cancellationToken);
    }

    /// <summary>
    /// The row when it exists and the evaluators allow this access. A null row always carries the error to report:
    /// <see cref="MotteBlobErrorCodes.NotFound"/> for absent or refused, or whatever the store itself said.
    /// </summary>
    async ValueTask<(MotteBlobMetadata? Record, MotteError? Error)> ReadAsync(
        string id, MotteBlobAccess access, CancellationToken cancellationToken)
    {
        var found = await metadata.FindAsync(id, cancellationToken);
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
