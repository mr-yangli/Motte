using System.Runtime.ExceptionServices;
using QuickSql.Transactions;
using Motte.Diagnostics;
using Motte.Uow;

namespace Motte.QuickSql;

/// <summary>Drives enlisted Motte contexts into one QuickSql transaction.</summary>
internal sealed class MotteQuickSqlUnitOfWork(
    MotteUnitOfWorkOptions options,
    IQuickSqlTransaction? transaction,
    Action<MotteQuickSqlUnitOfWork> onCompleted,
    Action<Exception> onPostCommitFailure) : IMotteUnitOfWork
{
    readonly List<IMotteUnitOfWorkParticipant> _participants = [];
    readonly List<Func<CancellationToken, ValueTask>> _preCommit = [];
    readonly List<Func<CancellationToken, ValueTask>> _postCommit = [];

    /// <inheritdoc />
    public MotteUnitOfWorkOptions Options { get; } = options;

    /// <inheritdoc />
    public bool IsCommitted { get; private set; }

    /// <inheritdoc />
    public bool IsCompleted { get; private set; }

    /// <inheritdoc />
    public void Enlist(IMotteUnitOfWorkParticipant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        if (IsCompleted)
        {
            throw new InvalidOperationException("Cannot enlist a participant in a completed unit of work.");
        }

        foreach (var existing in _participants)
        {
            // A participant can be enlisted by several application services in one use case.
            if (ReferenceEquals(existing, participant))
            {
                return;
            }
        }

        _participants.Add(participant);
    }

    /// <inheritdoc />
    public async ValueTask SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfCompleted();

        // Index-based rather than a snapshot: a participant can enlist another while saving (an audit writer
        // joins when it first sees a change), and that late participant still has to be saved in this pass.
        for (var index = 0; index < _participants.Count; index++)
        {
            await _participants[index].SaveChangesAsync(cancellationToken);
        }
    }

    /// <inheritdoc />
    public async ValueTask CommitAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfCompleted();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await SaveChangesAsync(cancellationToken);

            // Pre-commit callbacks can write, and a write can produce another callback (a late aggregate
            // event, for example). Each callback runs once; a save follows every batch so work produced
            // there commits inside the same transaction.
            while (_preCommit.Count > 0)
            {
                var callbacks = _preCommit.ToArray();
                _preCommit.Clear();
                foreach (var callback in callbacks)
                {
                    await callback(cancellationToken);
                }

                await SaveChangesAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            transaction?.Commit();
            IsCommitted = true;
        }
        catch
        {
            // A failed save leaves earlier participants' trackers holding rows that were never committed.
            // Clear them as part of rollback, but never let cleanup hide the original failure.
            try
            {
                await RollbackCoreAsync(CancellationToken.None);
            }
            catch
            {
            }

            throw;
        }
        finally
        {
            Complete();
        }

        if (!IsCommitted)
        {
            return;
        }

        // The commit is already durable: a callback failure is reported, never turned back into an error
        // that would invite the caller to repeat work that has happened.
        foreach (var callback in _postCommit)
        {
            try
            {
                await callback(CancellationToken.None);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                onPostCommitFailure(exception);
            }
        }
    }

    /// <inheritdoc />
    public void AddPreCommit(Func<CancellationToken, ValueTask> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        ThrowIfCompleted();
        _preCommit.Add(callback);
    }

    /// <inheritdoc />
    public void AddPostCommit(Func<CancellationToken, ValueTask> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        ThrowIfCompleted();
        _postCommit.Add(callback);
    }

    /// <inheritdoc />
    public async ValueTask RollbackAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (IsCompleted)
        {
            return;
        }

        await RollbackCoreAsync(cancellationToken);
    }

    async ValueTask RollbackCoreAsync(CancellationToken cancellationToken)
    {
        Exception? failure = null;
        try
        {
            transaction?.Rollback();
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        finally
        {
            Complete();
        }

        foreach (var participant in _participants)
        {
            await participant.RollbackAsync(cancellationToken);
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (IsCompleted)
        {
            return;
        }

        // No Commit means rollback. CancellationToken.None because cleanup must still run when the work
        // was cancelled; a cleanup failure must not replace an exception already in flight.
        try
        {
            await RollbackAsync(CancellationToken.None);
        }
        catch
        {
        }
    }

    void ThrowIfCompleted()
    {
        if (IsCompleted)
        {
            throw new InvalidOperationException("The unit of work is already committed or rolled back.");
        }
    }

    void Complete()
    {
        if (IsCompleted)
        {
            return;
        }

        IsCompleted = true;
        MotteDiagnostics.UnitOfWorks.Add(
            1,
            new KeyValuePair<string, object?>("outcome", IsCommitted ? "committed" : "aborted"));
        try
        {
            transaction?.Dispose();
        }
        finally
        {
            onCompleted(this);
        }
    }
}
