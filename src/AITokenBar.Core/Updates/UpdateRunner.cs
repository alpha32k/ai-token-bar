using System.ComponentModel;

namespace AITokenBar.Core.Updates;

internal enum UpdateRunResult
{
    Ready,
    Rejected,
    RetryRequired,
    Committed,
    Restored,
    ManualRecovery
}

internal sealed class UpdateProcessUnstoppedException : Exception;

internal sealed class UpdateRunner(UpdateInstallation installation, byte[] publicKeyPin,
    Func<string, CancellationToken, Task<bool>>? restartPrevious = null)
{
    private readonly byte[] _pin = publicKeyPin.ToArray();

    internal async Task<UpdateRunResult> ApplyAsync(UpdatePackage package, bool explicitRetry,
        Func<string, CancellationToken, Task<bool>> healthCheck, TimeSpan healthTimeout,
        CancellationToken cancellation = default)
    {
        await installation.Operations.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return await ApplyCoreAsync(package, explicitRetry, healthCheck, healthTimeout, cancellation)
                .ConfigureAwait(false);
        }
        finally
        {
            installation.Operations.Release();
        }
    }

    private async Task<UpdateRunResult> ApplyCoreAsync(UpdatePackage package, bool explicitRetry,
        Func<string, CancellationToken, Task<bool>> healthCheck, TimeSpan healthTimeout,
        CancellationToken cancellation)
    {
        if (healthTimeout <= TimeSpan.Zero || healthTimeout > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(healthTimeout));

        cancellation.ThrowIfCancellationRequested();
        var ready = await RecoverCoreAsync(cancellation).ConfigureAwait(false);
        if (ready != UpdateRunResult.Ready)
            return ready;

        var began = false;
        try
        {
            var previous = installation.ReadActive();
            var installedVersion = UpdateVersion.Parse(previous)!;
            var candidateVersion = UpdateVersion.Parse(package.Version);
            if (candidateVersion is not { IsStable: true } ||
                candidateVersion.CompareStableCandidateTo(installedVersion) <= 0)
                return UpdateRunResult.Rejected;

            if (!explicitRetry && installation.HasFailed(candidateVersion))
                return UpdateRunResult.RetryRequired;

            if (!await installation.StageAsync(package, _pin, cancellation).ConfigureAwait(false) ||
                !await installation.VerifyVersionAsync(package.Version, _pin, cancellation).ConfigureAwait(false))
                return UpdateRunResult.Rejected;

            if (installation.ReadActive() != previous ||
                !await installation.VerifyVersionAsync(previous, _pin, cancellation).ConfigureAwait(false))
                return UpdateRunResult.ManualRecovery;

            var journal = new UpdateJournal(previous, package.Version, UpdateTransactionStage.Preparing);
            installation.SaveJournal(journal);
            began = true;
            journal = Advance(journal, UpdateTransactionEvent.RollbackCopyVerified);
            cancellation.ThrowIfCancellationRequested();
            journal = Advance(journal, UpdateTransactionEvent.ActivationStarting);
            installation.SetActive(package.Version);
            journal = Advance(journal, UpdateTransactionEvent.CandidateStarted);

            bool healthy;
            try
            {
                healthy = await IsHealthyAsync(package.Version, healthCheck, healthTimeout, cancellation)
                    .ConfigureAwait(false);
            }
            catch (UpdateProcessUnstoppedException)
            {
                try
                {
                    Advance(journal, UpdateTransactionEvent.CandidateCouldNotStop);
                }
                catch (Exception exception) when (IsStorageError(exception))
                {
                }

                return UpdateRunResult.ManualRecovery;
            }

            if (!healthy)
                return await RestoreAsync(journal, installation.ReadActive()).ConfigureAwait(false);

            cancellation.ThrowIfCancellationRequested();
            Advance(journal, UpdateTransactionEvent.HealthConfirmed);
            return UpdateRunResult.Committed;
        }
        catch (Exception exception) when (IsStorageError(exception) || began && exception is OperationCanceledException)
        {
            if (!began)
                return UpdateRunResult.Rejected;

            var recovered = await RecoverCoreAsync(CancellationToken.None).ConfigureAwait(false);
            return recovered == UpdateRunResult.Ready ? UpdateRunResult.Rejected : recovered;
        }
    }

    internal async Task<UpdateRunResult> RecoverAsync(CancellationToken cancellation = default)
    {
        await installation.Operations.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return await RecoverCoreAsync(cancellation).ConfigureAwait(false);
        }
        finally
        {
            installation.Operations.Release();
        }
    }

    private async Task<UpdateRunResult> RecoverCoreAsync(CancellationToken cancellation)
    {
        try
        {
            var active = installation.ReadActive();
            var journal = installation.ReadJournal();
            if (journal is null)
                return await VerifyActiveAsync(active, cancellation).ConfigureAwait(false);

            switch (journal.Stage)
            {
                case UpdateTransactionStage.Activating:
                case UpdateTransactionStage.AwaitingHealth:
                case UpdateTransactionStage.Restoring:
                    return await RestoreAsync(journal, active).ConfigureAwait(false);
                case UpdateTransactionStage.RecoveryRequired:
                    return UpdateRunResult.ManualRecovery;
                case UpdateTransactionStage.Committed:
                    if (active != journal.Candidate)
                        return UpdateRunResult.ManualRecovery;
                    break;
                default:
                    if (active != journal.Previous)
                        return UpdateRunResult.ManualRecovery;
                    break;
            }

            var readiness = await VerifyActiveAsync(active, cancellation).ConfigureAwait(false);
            if (readiness == UpdateRunResult.Ready &&
                journal.Stage is UpdateTransactionStage.Preparing or UpdateTransactionStage.RollbackReady)
                Advance(journal, UpdateTransactionEvent.Interrupted);

            return readiness;
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            return UpdateRunResult.ManualRecovery;
        }
    }

    private async Task<UpdateRunResult> VerifyActiveAsync(string active, CancellationToken cancellation) =>
        await installation.VerifyVersionAsync(active, _pin, cancellation).ConfigureAwait(false)
            ? UpdateRunResult.Ready : UpdateRunResult.ManualRecovery;

    private async Task<UpdateRunResult> RestoreAsync(UpdateJournal journal, string active)
    {
        if (journal.Stage != UpdateTransactionStage.Restoring)
            journal = Advance(journal, UpdateTransactionEvent.Interrupted);

        try
        {
            if ((active != journal.Previous && active != journal.Candidate) ||
                !await installation.VerifyVersionAsync(journal.Previous, _pin).ConfigureAwait(false))
            {
                Advance(journal, UpdateTransactionEvent.Failed);
                return UpdateRunResult.ManualRecovery;
            }

            if (active != journal.Previous)
                installation.SetActive(journal.Previous);

            installation.RecordFailure(UpdateVersion.Parse(journal.Candidate)!);
            if (restartPrevious is not null &&
                !await IsHealthyAsync(journal.Previous, restartPrevious, TimeSpan.FromSeconds(15), CancellationToken.None)
                    .ConfigureAwait(false))
            {
                Advance(journal, UpdateTransactionEvent.Failed);
                return UpdateRunResult.ManualRecovery;
            }

            Advance(journal, UpdateTransactionEvent.PreviousVersionRestored);
            return UpdateRunResult.Restored;
        }
        catch (Exception exception) when (IsStorageError(exception) || exception is UpdateProcessUnstoppedException)
        {
            Advance(journal, UpdateTransactionEvent.Failed);
            return UpdateRunResult.ManualRecovery;
        }
    }

    private UpdateJournal Advance(UpdateJournal journal, UpdateTransactionEvent occurrence)
    {
        var next = UpdateTransaction.Next(journal.Stage, occurrence)
            ?? throw new InvalidOperationException("Invalid update transition.");
        var updated = journal with { Stage = next };
        installation.SaveJournal(updated);
        return updated;
    }

    private static async Task<bool> IsHealthyAsync(string version,
        Func<string, CancellationToken, Task<bool>> healthCheck, TimeSpan healthTimeout, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(healthTimeout);
        var token = deadline.Token;
        var pending = Task.Run(() => healthCheck(version, token));
        try
        {
            return await pending.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // Give the health monitor a bounded opportunity to stop the candidate before rollback.
            try
            {
                await pending.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new UpdateProcessUnstoppedException();
            }
            catch (Exception exception) when (IsHealthFailure(exception))
            {
            }

            return false;
        }
        catch (Exception exception) when (IsHealthFailure(exception))
        {
            return false;
        }
    }

    private static bool IsHealthFailure(Exception exception) =>
        exception is IOException or InvalidOperationException or Win32Exception or TimeoutException or OperationCanceledException;

    private static bool IsStorageError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException;
}
