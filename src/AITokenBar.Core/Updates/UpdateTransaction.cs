namespace AITokenBar.Core.Updates;

public enum UpdateTransactionStage
{
    Preparing,
    RollbackReady,
    Activating,
    AwaitingHealth,
    Restoring,
    Restored,
    Committed,
    Aborted,
    RecoveryRequired
}

public enum UpdateTransactionEvent
{
    RollbackCopyVerified,
    ActivationStarting,
    CandidateStarted,
    HealthConfirmed,
    Failed,
    Interrupted,
    PreviousVersionRestored,
    CandidateCouldNotStop
}

public static class UpdateTransaction
{
    // Persist Activating before changing the active version and Restoring before restoring the previous copy.
    public static UpdateTransactionStage? Next(UpdateTransactionStage current, UpdateTransactionEvent occurrence) =>
        (current, occurrence) switch
        {
            (UpdateTransactionStage.Preparing, UpdateTransactionEvent.RollbackCopyVerified) =>
                UpdateTransactionStage.RollbackReady,
            (UpdateTransactionStage.RollbackReady, UpdateTransactionEvent.ActivationStarting) =>
                UpdateTransactionStage.Activating,
            (UpdateTransactionStage.Activating, UpdateTransactionEvent.CandidateStarted) =>
                UpdateTransactionStage.AwaitingHealth,
            (UpdateTransactionStage.AwaitingHealth, UpdateTransactionEvent.HealthConfirmed) =>
                UpdateTransactionStage.Committed,
            (UpdateTransactionStage.Preparing or UpdateTransactionStage.RollbackReady,
                UpdateTransactionEvent.Failed or UpdateTransactionEvent.Interrupted) => UpdateTransactionStage.Aborted,
            (UpdateTransactionStage.Activating or UpdateTransactionStage.AwaitingHealth,
                UpdateTransactionEvent.Failed or UpdateTransactionEvent.Interrupted) => UpdateTransactionStage.Restoring,
            (UpdateTransactionStage.Restoring, UpdateTransactionEvent.Interrupted) => UpdateTransactionStage.Restoring,
            (UpdateTransactionStage.Restoring, UpdateTransactionEvent.PreviousVersionRestored) =>
                UpdateTransactionStage.Restored,
            (UpdateTransactionStage.Restoring, UpdateTransactionEvent.Failed) => UpdateTransactionStage.RecoveryRequired,
            (UpdateTransactionStage.AwaitingHealth, UpdateTransactionEvent.CandidateCouldNotStop) =>
                UpdateTransactionStage.RecoveryRequired,
            _ => null
        };
}
