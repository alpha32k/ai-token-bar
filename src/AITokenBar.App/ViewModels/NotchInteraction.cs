namespace AITokenBar.App.ViewModels;

public enum HoverTransition
{
    None,
    Open,
    Close
}

public sealed class NotchInteraction
{
    public static readonly TimeSpan OpenDelay = TimeSpan.FromMilliseconds(50);
    public static readonly TimeSpan CloseDelay = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan AnimationDuration = TimeSpan.FromMilliseconds(100);

    public bool IsHidden { get; private set; }
    public bool IsVisible => !IsHidden || IsSettingsOpen;
    public bool IsExpanded { get; private set; }
    public bool IsPinned { get; private set; }
    public bool IsSettingsOpen { get; private set; }
    public bool IsDragging { get; private set; }

    public HoverTransition EvaluateHover(bool pointerInside)
    {
        if (!IsVisible || IsPinned || IsSettingsOpen || IsDragging || IsExpanded == pointerInside)
            return HoverTransition.None;

        return pointerInside ? HoverTransition.Open : HoverTransition.Close;
    }

    public void ApplyHover(bool pointerInside)
    {
        if (EvaluateHover(pointerInside) != HoverTransition.None)
            IsExpanded = pointerInside;
    }

    public void OpenPanel()
    {
        if (IsVisible && !IsDragging)
            IsExpanded = true;
    }

    public void TogglePin()
    {
        IsPinned = !IsPinned;
        if (IsPinned)
            OpenPanel();
    }

    public void OpenSettings()
    {
        IsSettingsOpen = true;
        IsExpanded = true;
    }

    public void CloseSettings()
    {
        IsSettingsOpen = false;
        if (IsHidden)
            IsExpanded = false;
    }

    public void SetHidden(bool hidden)
    {
        if (IsHidden == hidden)
            return;

        IsHidden = hidden;
        IsSettingsOpen = false;
        IsExpanded = !hidden && IsPinned;
    }

    public void BeginDrag()
    {
        IsDragging = true;
        IsExpanded = false;
        CloseSettings();
    }

    public void EndDrag()
    {
        IsDragging = false;
        IsExpanded = IsVisible && IsPinned;
    }
}
