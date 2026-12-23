using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Motte.Uow;
using QuickRedis;

namespace Motte.Idempotency.QuickRedis;

/// <summary>QuickRedis implementation of the idempotency store using atomic Lua state transitions.</summary>
/// <remarks>
/// <para>
/// Each partition, operation and key maps to one Redis hash holding the request fingerprint, status, lease
/// and replay response, with a server-side TTL for the lease or retention window. Acquire, complete and
/// release are single-key Lua scripts, so the status decision and its write happen in one server command and
/// two concurrent retries cannot both claim the key.
/// </para>
/// <para>
/// Redis cannot join the database transaction of the business write. When an ambient unit of work is open,
/// <see cref="CompleteAsync"/> defers the write to its post-commit phase, so a rolled-back request never
/// leaves a replayable answer behind; a failure between the commit and that write leaves the key claimed
/// until its lease expires, and the retry runs the operation again.
/// </para>
/// </remarks>
public sealed class MotteQuickRedisIdempotencyStore : IMotteIdempotencyStore, IMotteRedisIdempotencyHealth
{
    const int ReplyAcquired = 1;
    const int ReplyInProgress = 2;
    const int ReplyReplay = 3;
    const int ReplyConflict = 4;

    static readonly JsonSerializerOptions HeaderOptions = new(JsonSerializerDefaults.Web);

    static readonly byte[] AcquireScript = Encoding.UTF8.GetBytes(
        """
        local key = KEYS[1]
        local fingerprint = ARGV[1]
        local lease = ARGV[2]
        local ttl = tonumber(ARGV[3])
        local status = redis.call('HGET', key, 'status')
        if not status then
            redis.call('HSET', key, 'fingerprint', fingerprint, 'lease', lease, 'status', 'running')
            redis.call('PEXPIRE', key, ttl)
            return {1, lease}
        end
        if status == 'done' then
            if redis.call('HGET', key, 'fingerprint') == fingerprint then
                return {
                    3, '',
                    0,
                    redis.call('HGET', key, 'responseStatus') or '',
                    redis.call('HGET', key, 'responseContentType') or '',
                    redis.call('HGET', key, 'responseHeaders') or '',
                    redis.call('HGET', key, 'responseBody') or ''
                }
            end
            return {4}
        end
        if status == 'running' and redis.call('HGET', key, 'fingerprint') ~= fingerprint then
            return {4}
        end
        local remaining = redis.call('PTTL', key)
        if remaining < 1000 then
            remaining = 1000
        elseif remaining > 30000 then
            remaining = 30000
        end
        return {2, '', remaining}
        """);

    static readonly byte[] CompleteScript = Encoding.UTF8.GetBytes(
        """
        local key = KEYS[1]
        local lease = ARGV[1]
        if redis.call('HGET', key, 'status') ~= 'running' then
            return 0
        end
        if redis.call('HGET', key, 'lease') ~= lease then
            return 0
        end
        redis.call('HSET', key,
            'status', 'done',
            'responseStatus', ARGV[2],
            'responseContentType', ARGV[3],
            'responseHeaders', ARGV[4],
            'responseBody', ARGV[5])
        redis.call('PEXPIRE', key, tonumber(ARGV[6]))
        return 1
        """);

    static readonly byte[] ReleaseScript = Encoding.UTF8.GetBytes(
        """
        local key = KEYS[1]
        local lease = ARGV[1]
        if redis.call('HGET', key, 'status') ~= 'running' then
            return 0
        end
        if redis.call('HGET', key, 'lease') ~= lease then
            return 0
        end
        redis.call('DEL', key)
        return 1
        """);

    readonly IRedisClient _redis;
    readonly string _prefix;
    readonly TimeProvider _timeProvider;
    readonly IMotteUnitOfWorkManager? _unitOfWorks;

    /// <summary>Creates a store over one client, validating the key namespace up front.</summary>
    /// <param name="redis">The Redis client shared by this provider.</param>
    /// <param name="options">Provider options holding the key prefix.</param>
    /// <param name="timeProvider">Clock used to turn the absolute expiry into a server TTL.</param>
    /// <param name="unitOfWorks">
    /// Optional unit of work manager; when active, completions are persisted after the business transaction
    /// commits instead of immediately.
    /// </param>
    public MotteQuickRedisIdempotencyStore(
        IRedisClient redis,
        IOptions<MotteRedisIdempotencyOptions> options,
        TimeProvider timeProvider,
        IMotteUnitOfWorkManager? unitOfWorks = null)
    {
        ArgumentNullException.ThrowIfNull(redis);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        options.Value.Validate();

        _redis = redis;
        _prefix = options.Value.ResolveKeyPrefix();
        _timeProvider = timeProvider;
        _unitOfWorks = unitOfWorks;
    }

    /// <inheritdoc />
    public async ValueTask<MotteIdempotencyAcquisition> TryAcquireAsync(
        string partitionKey,
        string operation,
        string idempotencyKey,
        ReadOnlyMemory<byte> requestFingerprint,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        var key = _prefix + ComputeId(partitionKey, operation, idempotencyKey);
        var fingerprint = Convert.ToHexString(requestFingerprint.Span);
        var leaseId = Guid.NewGuid().ToString("N");
        var ttl = ToTtlMilliseconds(expiresAt);

        try
        {
            var reply = await _redis.EvalAsync(
                AcquireScript,
                key,
                [
                    fingerprint,
                    leaseId,
                    ttl.ToString(CultureInfo.InvariantCulture),
                ],
                cancellationToken);
            var fields = reply.AsArray();
            if (fields.Length == 0)
            {
                throw new MotteIdempotencyStoreUnavailableException(
                    "The idempotency store returned an empty acquisition reply.");
            }

            switch ((int)fields[0].AsValue().ToInt64())
            {
                case ReplyAcquired:
                    return new MotteIdempotencyAcquisition(MotteIdempotencyAcquisitionStatus.Acquired, leaseId);
                case ReplyInProgress:
                    var retryMilliseconds = fields.Length > 2 ? fields[2].AsValue().ToInt64() : 1000;
                    return new MotteIdempotencyAcquisition(
                        MotteIdempotencyAcquisitionStatus.InProgress,
                        RetryAfter: TimeSpan.FromMilliseconds(Math.Max(1000, retryMilliseconds)));
                case ReplyReplay:
                    return new MotteIdempotencyAcquisition(
                        MotteIdempotencyAcquisitionStatus.Replay,
                        Response: ReadResponse(fields));
                case ReplyConflict:
                    return new MotteIdempotencyAcquisition(MotteIdempotencyAcquisitionStatus.Conflict);
                default:
                    throw new MotteIdempotencyStoreUnavailableException(
                        "The idempotency store returned an unknown acquisition reply.");
            }
        }
        catch (MotteIdempotencyStoreUnavailableException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new MotteIdempotencyStoreUnavailableException(
                "The idempotency key could not be acquired.", exception);
        }
    }

    /// <inheritdoc />
    public async ValueTask ReleaseAsync(
        string partitionKey,
        string operation,
        string idempotencyKey,
        string leaseId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseId);

        var key = _prefix + ComputeId(partitionKey, operation, idempotencyKey);
        try
        {
            await _redis.EvalAsync(
                ReleaseScript,
                key,
                [leaseId],
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new MotteIdempotencyStoreUnavailableException(
                "The idempotency lease could not be released.", exception);
        }
    }

    /// <inheritdoc />
    public async ValueTask CompleteAsync(
        string partitionKey,
        string operation,
        string idempotencyKey,
        string leaseId,
        MotteIdempotencyResponse response,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseId);
        ArgumentNullException.ThrowIfNull(response);

        var snapshot = new CompletionSnapshot(
            _prefix + ComputeId(partitionKey, operation, idempotencyKey),
            leaseId,
            response.StatusCode,
            response.ContentType ?? string.Empty,
            JsonSerializer.Serialize(response.Headers, HeaderOptions),
            response.Body.ToArray(),
            ToTtlMilliseconds(expiresAt));

        var active = _unitOfWorks?.Current;
        if (active is { IsCompleted: false })
        {
            // Post-commit, not a participant save: Redis cannot join the database transaction, and writing
            // before the commit succeeds would publish a replayable answer for a transaction that may still
            // roll back. The unit of work reports a failure here instead of throwing at the caller.
            active.AddPostCommit(_ => PersistCompletionAsync(snapshot, CancellationToken.None));
            return;
        }

        await PersistCompletionAsync(snapshot, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<bool> PingAsync(CancellationToken cancellationToken) => _redis.PingAsync(cancellationToken);

    async ValueTask PersistCompletionAsync(CompletionSnapshot snapshot, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await _redis.EvalAsync(
                CompleteScript,
                snapshot.Key,
                [
                    snapshot.LeaseId,
                    snapshot.StatusCode.ToString(CultureInfo.InvariantCulture),
                    snapshot.ContentType,
                    snapshot.Headers,
                    snapshot.Body,
                    snapshot.TtlMilliseconds.ToString(CultureInfo.InvariantCulture),
                ],
                cancellationToken);
            if (reply.AsValue().ToInt64() == 0)
            {
                throw new MotteIdempotencyStoreUnavailableException("The idempotency lease is no longer valid.");
            }
        }
        catch (MotteIdempotencyStoreUnavailableException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new MotteIdempotencyStoreUnavailableException(
                "The idempotency completion record could not be persisted.", exception);
        }
    }

    static MotteIdempotencyResponse ReadResponse(RedisResult[] fields)
    {
        var statusCode = fields.Length > 3 ? (int)fields[3].AsValue().ToInt64() : 0;
        var contentType = fields.Length > 4 ? fields[4].AsValue().ToNullableString() : null;
        var headers = fields.Length > 5 ? fields[5].AsValue().ToNullableString() : null;
        var body = fields.Length > 6 ? fields[6].AsValue().ToArray() : null;
        var restoredHeaders = string.IsNullOrEmpty(headers)
            ? new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            : JsonSerializer.Deserialize<Dictionary<string, string[]>>(headers, HeaderOptions)
                ?? new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        return new MotteIdempotencyResponse(
            statusCode,
            string.IsNullOrEmpty(contentType) ? null : contentType,
            body ?? [],
            restoredHeaders);
    }

    static string ComputeId(string partitionKey, string operation, string idempotencyKey)
    {
        var bytes = Encoding.UTF8.GetBytes($"{partitionKey}\n{operation}\n{idempotencyKey}");
        try
        {
            return Convert.ToHexString(SHA256.HashData(bytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    long ToTtlMilliseconds(DateTimeOffset expiresAt)
    {
        var remaining = Math.Ceiling((expiresAt - _timeProvider.GetUtcNow()).TotalMilliseconds);
        return remaining <= 0 ? 1 : (long)remaining;
    }

    sealed record CompletionSnapshot(
        string Key,
        string LeaseId,
        int StatusCode,
        string ContentType,
        string Headers,
        byte[] Body,
        long TtlMilliseconds);
}
