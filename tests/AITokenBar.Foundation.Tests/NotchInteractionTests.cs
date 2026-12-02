using AITokenBar.App.ViewModels;

namespace AITokenBar.Foundation.Tests;

internal static class NotchInteractionTests
{
    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(HoverDelaysAndReversal), HoverDelaysAndReversal),
        (nameof(PinAndSettingsHoldIndependently), PinAndSettingsHoldIndependently),
        (nameof(TemporaryTraySettingsPreservesHiddenState), TemporaryTraySettingsPreservesHiddenState),
        (nameof(DraggingCollapsesAndPreservesPin), DraggingCollapsesAndPreservesPin)
    ];

    private static Task HoverDelaysAndReversal()
    {
        var state = new NotchInteraction();
        Assert.Equal(TimeSpan.FromMilliseconds(50), NotchInteraction.OpenDelay);
        Assert.Equal(TimeSpan.FromMilliseconds(100), NotchInteraction.CloseDelay);
        Assert.Equal(TimeSpan.FromMilliseconds(100), NotchInteraction.AnimationDuration);
        Assert.Equal(HoverTransition.Open, state.EvaluateHover(true));
        state.ApplyHover(false);
        Assert.True(!state.IsExpanded);
        state.ApplyHover(true);
        Assert.True(state.IsExpanded);
        Assert.Equal(HoverTransition.Close, state.EvaluateHover(false));
        state.ApplyHover(true);
        Assert.True(state.IsExpanded);
        state.ApplyHover(false);
        Assert.True(!state.IsExpanded);
        return Task.CompletedTask;
    }

    private static Task PinAndSettingsHoldIndependently()
    {
        var state = new NotchInteraction();
        state.OpenPanel();
        state.TogglePin();
        state.OpenSettings();
        state.CloseSettings();
        Assert.True(state.IsPinned && state.IsExpanded);
        Assert.Equal(HoverTransition.None, state.EvaluateHover(false));
        state.OpenSettings();
        state.TogglePin();
        Assert.True(!state.IsPinned && state.IsSettingsOpen && state.IsExpanded);
        Assert.Equal(HoverTransition.None, state.EvaluateHover(false));
        state.CloseSettings();
        Assert.Equal(HoverTransition.Close, state.EvaluateHover(false));
        return Task.CompletedTask;
    }

    private static Task TemporaryTraySettingsPreservesHiddenState()
    {
        var state = new NotchInteraction();
        state.SetHidden(true);
        state.OpenSettings();
        Assert.True(state.IsHidden && state.IsVisible && state.IsExpanded && state.IsSettingsOpen);
        state.CloseSettings();
        Assert.True(state.IsHidden && !state.IsVisible && !state.IsExpanded);
        state.SetHidden(false);
        Assert.True(state.IsVisible && !state.IsExpanded);
        return Task.CompletedTask;
    }

    private static Task DraggingCollapsesAndPreservesPin()
    {
        var state = new NotchInteraction();
        state.OpenPanel();
        state.TogglePin();
        state.BeginDrag();
        Assert.True(state.IsDragging && state.IsPinned && !state.IsExpanded);
        Assert.Equal(HoverTransition.None, state.EvaluateHover(true));
        state.EndDrag();
        Assert.True(!state.IsDragging && state.IsExpanded && state.IsPinned);
        return Task.CompletedTask;
    }
}
