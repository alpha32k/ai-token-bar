namespace AITokenBar.Providers.Statusline;

// The pilot host supplies these checks before it prepares any provider setting.
public sealed record StatuslinePilotApproval(bool UserConsented, bool ProviderPolicyAllows,
    bool IsolatedSession, bool PreservesExistingStatusline, bool BridgeVerified)
{
    internal bool AllowsPreparation => UserConsented && ProviderPolicyAllows && IsolatedSession
        && PreservesExistingStatusline && BridgeVerified;
}
