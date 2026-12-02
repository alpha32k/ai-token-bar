using System.Drawing;
using AITokenBar.App.Windows;

namespace AITokenBar.Foundation.Tests;

internal static class DisplayTopologyTests
{
    private static readonly DisplayArea Primary = new(
        "primary", @"\\.\DISPLAY1", new Rectangle(0, 0, 1920, 1080), new Rectangle(0, 0, 1920, 1040), true);
    private static readonly DisplayArea Secondary = new(
        "secondary", @"\\.\DISPLAY2", new Rectangle(-1000, -900, 1000, 900), new Rectangle(-950, -900, 950, 900), false);

    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(SelectsSavedMonitorInVerticalArrangement), SelectsSavedMonitorInVerticalArrangement),
        (nameof(SelectsMonitorFromSavedDeviceName), SelectsMonitorFromSavedDeviceName),
        (nameof(DisconnectedMonitorFallsBackToPrimary), DisconnectedMonitorFallsBackToPrimary),
        (nameof(ResetCentersOnTheDisplay), ResetCentersOnTheDisplay),
        (nameof(ExpansionPreservesCenterWhereItFits), ExpansionPreservesCenterWhereItFits),
        (nameof(ExpansionClampsAtSideWorkArea), ExpansionClampsAtSideWorkArea),
        (nameof(DraggedCenterRoundTripsAtRightEdge), DraggedCenterRoundTripsAtRightEdge),
        (nameof(OversizedWindowClampsToWorkAreaLeft), OversizedWindowClampsToWorkAreaLeft)
    ];

    private static Task SelectsSavedMonitorInVerticalArrangement()
    {
        Assert.Equal(Secondary, DisplayTopology.Select([Primary, Secondary], "SECONDARY"));
        return Task.CompletedTask;
    }

    private static Task SelectsMonitorFromSavedDeviceName()
    {
        Assert.Equal(Secondary, DisplayTopology.Select([Primary, Secondary], @"\\.\display2"));
        return Task.CompletedTask;
    }

    private static Task DisconnectedMonitorFallsBackToPrimary()
    {
        Assert.Equal(Primary, DisplayTopology.Select([Secondary, Primary], "disconnected"));
        return Task.CompletedTask;
    }

    private static Task ResetCentersOnTheDisplay()
    {
        Assert.Equal(-560, DisplayTopology.GetLeft(Secondary, 120, 0.5));
        return Task.CompletedTask;
    }

    private static Task ExpansionPreservesCenterWhereItFits()
    {
        Assert.Equal(-660, DisplayTopology.GetLeft(Secondary, 120, 0.4));
        Assert.Equal(-780, DisplayTopology.GetLeft(Secondary, 360, 0.4));
        return Task.CompletedTask;
    }

    private static Task ExpansionClampsAtSideWorkArea()
    {
        Assert.Equal(-940, DisplayTopology.GetLeft(Secondary, 120, 0.12));
        Assert.Equal(-950, DisplayTopology.GetLeft(Secondary, 360, 0.12));
        return Task.CompletedTask;
    }

    private static Task DraggedCenterRoundTripsAtRightEdge()
    {
        var position = DisplayTopology.GetPosition(Secondary, 120, 200);
        Assert.Equal(0.94, position);
        Assert.Equal(-120, DisplayTopology.GetLeft(Secondary, 120, position));
        return Task.CompletedTask;
    }

    private static Task OversizedWindowClampsToWorkAreaLeft()
    {
        Assert.Equal(-950, DisplayTopology.GetLeft(Secondary, 1200, 0.5));
        return Task.CompletedTask;
    }
}
