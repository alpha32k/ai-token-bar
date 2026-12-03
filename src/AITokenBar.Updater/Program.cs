namespace AITokenBar.Updater;

internal static class Program
{
    private const int DeploymentTrustUnavailable = 78;

    // Activation requires a production trust pin and the approved installer layout.
    private static int Main() => DeploymentTrustUnavailable;
}
