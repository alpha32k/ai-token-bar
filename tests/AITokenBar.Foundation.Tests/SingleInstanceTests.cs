using AITokenBar.App.Windows;

namespace AITokenBar.Foundation.Tests;

internal static class SingleInstanceTests
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(5);

    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(ConcurrentLaunchesHaveOnePrimary), ConcurrentLaunchesHaveOnePrimary),
        (nameof(EarlyRevealReachesThePrimary), EarlyRevealReachesThePrimary),
        (nameof(PrimaryReceivesRepeatedRequests), PrimaryReceivesRepeatedRequests),
        (nameof(SecondaryCanReachAReplacementPrimary), SecondaryCanReachAReplacementPrimary),
    ];

    private static async Task ConcurrentLaunchesHaveOnePrimary()
    {
        var name = NewName();
        var launches = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => SingleInstanceGate.Open(name)))
            .ToArray();
        try
        {
            var instances = await Task.WhenAll(launches);
            Assert.Equal(1, instances.Count(instance => instance.IsPrimary));
        }
        finally
        {
            foreach (var launch in launches.Where(launch => launch.IsCompletedSuccessfully))
                launch.Result.Dispose();
        }
    }

    private static async Task EarlyRevealReachesThePrimary()
    {
        var name = NewName();
        using var primary = SingleInstanceGate.Open(name);
        using (var secondary = SingleInstanceGate.Open(name))
        {
            Assert.True(primary.IsPrimary);
            Assert.Equal(false, secondary.IsPrimary);
            secondary.RequestReveal();
        }

        var reveal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        primary.RevealRequested += (_, _) => reveal.TrySetResult();
        await reveal.Task.WaitAsync(SignalTimeout);
    }

    private static async Task PrimaryReceivesRepeatedRequests()
    {
        var name = NewName();
        using var notifications = new SemaphoreSlim(0);
        using var primary = SingleInstanceGate.Open(name);
        using var secondary = SingleInstanceGate.Open(name);
        primary.RevealRequested += (_, _) => notifications.Release();

        secondary.RequestReveal();
        Assert.True(await notifications.WaitAsync(SignalTimeout));
        secondary.RequestReveal();
        Assert.True(await notifications.WaitAsync(SignalTimeout));
    }

    private static async Task SecondaryCanReachAReplacementPrimary()
    {
        var name = NewName();
        using var primary = SingleInstanceGate.Open(name);
        using var secondary = SingleInstanceGate.Open(name);
        primary.Dispose();
        secondary.RequestReveal();

        using var replacement = SingleInstanceGate.Open(name);
        Assert.True(replacement.IsPrimary);
        var reveal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        replacement.RevealRequested += (_, _) => reveal.TrySetResult();
        await reveal.Task.WaitAsync(SignalTimeout);
    }

    private static string NewName() => $"AITokenBar.Tests.{Guid.NewGuid():N}";
}
