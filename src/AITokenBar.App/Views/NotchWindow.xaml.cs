using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AITokenBar.App.ViewModels;
using AITokenBar.App.Windows;
using AITokenBar.Core.Settings;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace AITokenBar.App.Views;

public partial class NotchWindow : Window
{
    private const double NotchWidth = 120;
    private const double NotchHeight = 24;
    private const double PanelWidth = 360;
    private readonly NotchViewModel model;
    private readonly NotchInteraction interaction = new();
    private readonly DispatcherTimer hoverTimer;
    private DisplayArea display;
    private HoverTransition pendingHover;
    private AppTheme appliedTheme;
    private IntPtr handle;
    private int physicalLeft;
    private int physicalTop = int.MinValue;
    private int dragDownX;
    private double dragOffset;
    private double? dragPosition;
    private bool dragArmed;
    private bool allowClose;
    private bool layoutQueued;
    private bool popupMoveQueued;
    private bool reanchoringPopup;
    private bool keyboardNavigation;
    private bool panelShown;
    private SettingsPanel? settingsView;

    public NotchWindow(NotchViewModel model)
    {
        this.model = model;
        appliedTheme = model.Settings.Theme;
        ThemePalette.Apply(Application.Current.Resources, appliedTheme);
        InitializeComponent();
        DataContext = model;
        SettingsOverlay.CustomPopupPlacementCallback = PlaceSettings;
        hoverTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher);
        hoverTimer.Tick += FinishHover;
        interaction.SetHidden(model.Settings.NotchHidden);
        SetDisplays();
        model.PropertyChanged += ModelChanged;
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        SystemEvents.UserPreferenceChanged += SystemPreferenceChanged;
    }

    public event EventHandler? ExitRequested;
    public event EventHandler? PanelOpened;

    public void ShowInitialState() => ApplyInteraction(animate: false);

    public void ShowSettingsFromTray() => OpenSettings();

    public Task ToggleHiddenAsync() => model.ApplyAsync(model.Settings with { NotchHidden = !interaction.IsHidden });

    public Task RevealIfHiddenAsync() => interaction.IsHidden
        ? model.ApplyAsync(model.Settings with { NotchHidden = false }) : Task.CompletedTask;

    public void CloseForExit()
    {
        allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!allowClose)
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(() => ExitRequested?.Invoke(this, EventArgs.Empty), DispatcherPriority.Normal);
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        hoverTimer.Stop();
        SettingsOverlay.IsOpen = false;
        model.PropertyChanged -= ModelChanged;
        SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        SystemEvents.UserPreferenceChanged -= SystemPreferenceChanged;
        base.OnClosed(e);
    }

    private void InitializeHandle(object? sender, EventArgs e)
    {
        handle = new WindowInteropHelper(this).Handle;
        PositionWindow();
    }

    private void WindowSizeChanged(object sender, SizeChangedEventArgs e) => PositionWindow();

    private void WindowDpiChanged(object sender, DpiChangedEventArgs e)
    {
        physicalTop = int.MinValue;
        ScheduleLayout();
    }

    private void DisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(RefreshDisplays, DispatcherPriority.Normal);

    private void SystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            ThemePalette.Apply(Application.Current.Resources, appliedTheme);
            if (e.Category == UserPreferenceCategory.Desktop)
                RefreshDisplays();
        });
    }

    private void RefreshDisplays()
    {
        SetDisplays();
        ApplyInteraction(animate: false);
    }

    private void SetDisplays()
    {
        var displays = DisplayTopology.GetDisplays();
        display = DisplayTopology.Select(displays, model.Settings.SelectedMonitorId);
        model.SetDisplays(displays);
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NotchViewModel.Settings))
        {
            if (appliedTheme != model.Settings.Theme)
            {
                appliedTheme = model.Settings.Theme;
                ThemePalette.Apply(Application.Current.Resources, appliedTheme);
            }

            if (interaction.IsHidden != model.Settings.NotchHidden)
            {
                interaction.SetHidden(model.Settings.NotchHidden);
                ApplyInteraction(animate: false);
            }
        }
        if (e.PropertyName == nameof(NotchViewModel.EffectiveMonitorId) && model.EffectiveMonitorId != display.Id)
            display = DisplayTopology.Select(DisplayTopology.GetDisplays(), model.EffectiveMonitorId);
        ScheduleLayout();
    }

    private void ScheduleLayout()
    {
        if (layoutQueued)
            return;

        layoutQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            layoutQueued = false;
            if (!allowClose)
                ApplyInteraction(animate: false);
        }, DispatcherPriority.Loaded);
    }

    private void PointerBoundary(object sender, MouseEventArgs e) => QueueHover();

    private bool InteractionHeld => IsMouseOver || settingsView is { IsMouseOver: true } or { IsDropdownOpen: true }
        || keyboardNavigation && IsKeyboardFocusWithin
        || interaction.IsExpanded && (model.ConsentProvider is not null || model.UpdateState == UpdateVisualState.Confirming);

    private void QueueHover()
    {
        var transition = interaction.EvaluateHover(InteractionHeld);
        if (transition == pendingHover)
            return;

        hoverTimer.Stop();
        pendingHover = transition;
        if (transition == HoverTransition.None)
            return;

        hoverTimer.Interval = transition == HoverTransition.Open ? NotchInteraction.OpenDelay : NotchInteraction.CloseDelay;
        hoverTimer.Start();
    }

    private void FinishHover(object? sender, EventArgs e)
    {
        hoverTimer.Stop();
        var transition = pendingHover;
        pendingHover = HoverTransition.None;
        if (transition != interaction.EvaluateHover(InteractionHeld))
        {
            QueueHover();
            return;
        }

        interaction.ApplyHover(InteractionHeld);
        ApplyInteraction(animate: true);
    }

    private void ApplyInteraction(bool animate)
    {
        if (!interaction.IsSettingsOpen)
        {
            settingsView?.CloseDropdown();
            SettingsOverlay.IsOpen = false;
        }

        if (!interaction.IsVisible)
        {
            panelShown = false;
            hoverTimer.Stop();
            pendingHover = HoverTransition.None;
            if (IsVisible)
                Hide();
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var maxWidth = Math.Max(NotchWidth, display.WorkArea.Width / dpi.DpiScaleX);
        var maxHeight = Math.Max(NotchHeight, (display.WorkArea.Bottom - display.Bounds.Top) / dpi.DpiScaleY);
        var expandedWidth = Math.Min(PanelWidth, maxWidth);
        PanelContent.Width = Math.Max(1, expandedWidth - 2);
        PanelScroll.MaxHeight = Math.Max(1, maxHeight - 42);
        if (settingsView is { } settings)
        {
            settings.Width = Math.Min(320, expandedWidth - 12);
            settings.MaxHeight = Math.Max(1, maxHeight - 48);
        }

        var expanded = interaction.IsExpanded;
        var opened = expanded && !panelShown;
        panelShown = expanded;
        PanelContent.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        NotchGrip.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        if (expanded)
            PanelContent.Measure(new Size(PanelContent.Width, double.PositiveInfinity));
        var height = expanded ? Math.Min(maxHeight, Math.Max(NotchHeight, Math.Ceiling(PanelContent.DesiredSize.Height + 1))) : NotchHeight;
        var width = expanded ? expandedWidth : NotchWidth;
        var animated = IsVisible && animate && model.Settings.AnimationEnabled && !interaction.IsDragging;
        ApplySize(WidthProperty, Width, width, animated);
        ApplySize(HeightProperty, Height, height, animated);

        PinButton.IsChecked = interaction.IsPinned;
        SettingsButton.SetResourceReference(ForegroundProperty, interaction.IsSettingsOpen ? "AccentBrush" : "TextBrush");

        if (!IsVisible)
            Show();

        PositionWindow();
        QueueHover();
        if (opened)
            PanelOpened?.Invoke(this, EventArgs.Empty);
    }

    private void ApplySize(DependencyProperty property, double from, double target, bool animate)
    {
        if (Math.Abs(from - target) < 0.05)
            return;

        BeginAnimation(property, null);
        SetValue(property, target);
        if (!animate)
            return;

        var animation = new DoubleAnimation(from, target, new Duration(NotchInteraction.AnimationDuration))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(property, animation);
    }

    private void PositionWindow()
    {
        if (handle == IntPtr.Zero || display.Bounds.Width <= 0)
            return;

        var width = Math.Max(1, (int)Math.Round(Width * VisualTreeHelper.GetDpi(this).DpiScaleX));
        var nextLeft = DisplayTopology.GetLeft(display, width, dragPosition ?? model.Settings.NotchHorizontalPosition);
        var nextTop = display.Bounds.Top;
        var moved = nextLeft != physicalLeft || nextTop != physicalTop;
        if (!moved)
            return;
        physicalLeft = nextLeft;
        physicalTop = nextTop;
        const uint noSize = 0x0001;
        const uint noZOrder = 0x0004;
        const uint noActivate = 0x0010;
        SetWindowPos(handle, IntPtr.Zero, physicalLeft, physicalTop, 0, 0, noSize | noZOrder | noActivate);
        if (SettingsOverlay.IsOpen && !popupMoveQueued)
        {
            popupMoveQueued = true;
            Dispatcher.BeginInvoke(ReanchorSettings, DispatcherPriority.Loaded);
        }
    }

    private void ReanchorSettings()
    {
        popupMoveQueued = false;
        if (!interaction.IsSettingsOpen || !SettingsOverlay.IsOpen || allowClose || settingsView is not { } settings)
            return;

        settings.CloseDropdown();
        var focused = settings.IsKeyboardFocusWithin ? Keyboard.FocusedElement : null;
        // WPF does not move an open popup when its placement target's window moves.
        reanchoringPopup = true;
        try
        {
            SettingsOverlay.IsOpen = false;
            SettingsOverlay.IsOpen = true;
        }
        finally
        {
            reanchoringPopup = false;
        }
        if (focused is not null)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (SettingsOverlay.IsOpen && !allowClose)
                    Keyboard.Focus(focused);
            }, DispatcherPriority.Input);
        }
    }

    private static CustomPopupPlacement[] PlaceSettings(Size popupSize, Size targetSize, Point offset) =>
        [new(new Point(targetSize.Width - popupSize.Width, targetSize.Height + 5), PopupPrimaryAxis.Horizontal)];

    private void MainPointerDown(object sender, MouseButtonEventArgs e)
    {
        keyboardNavigation = false;
        if (interaction.IsSettingsOpen && !SettingsButton.IsMouseOver && settingsView?.IsMouseOver != true)
            CloseSettings();
        else
            QueueHover();
    }

    private void OutsideApplication(object? sender, EventArgs e)
    {
        keyboardNavigation = false;
        if (interaction.IsSettingsOpen)
            CloseSettings();
        else
            QueueHover();
    }

    private void OutsideDropdownPressed(object? sender, MouseButtonEventArgs e)
    {
        if (!interaction.IsSettingsOpen || settingsView is not { IsVisible: true } settings ||
            PresentationSource.FromVisual(settings) is null)
            return;

        var cursor = Forms.Cursor.Position;
        var point = settings.PointFromScreen(new Point(cursor.X, cursor.Y));
        if (new Rect(settings.RenderSize).Contains(point))
            return;

        e.Handled = true;
        CloseSettings();
    }

    private void MainKeyDown(object sender, KeyEventArgs e)
    {
        keyboardNavigation = true;
        if (e.Key == Key.Escape && interaction.IsSettingsOpen)
        {
            if (settingsView is { IsDropdownOpen: true } settings)
                settings.CloseDropdown();
            else
                CloseSettings(restoreKeyboardFocus: true);
            e.Handled = true;
        }
        QueueHover();
    }

    private void OpenGrip(object sender, RoutedEventArgs e)
    {
        keyboardNavigation = true;
        interaction.OpenPanel();
        ApplyInteraction(animate: true);
        PinButton.Focus();
        QueueHover();
    }

    private void TogglePin(object sender, RoutedEventArgs e)
    {
        interaction.TogglePin();
        ApplyInteraction(animate: false);
    }

    private void ToggleSettings(object sender, RoutedEventArgs e)
    {
        if (interaction.IsSettingsOpen)
        {
            CloseSettings();
            return;
        }

        OpenSettings();
    }

    private void OpenSettings()
    {
        if (settingsView is null)
        {
            settingsView = new SettingsPanel { DataContext = model };
            settingsView.ExitRequested += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
            settingsView.ConnectionRequested += (_, _) => CloseSettings();
            settingsView.OutsideDropdownPressed += OutsideDropdownPressed;
            settingsView.PreviewKeyDown += MainKeyDown;
            SettingsOverlay.Child = settingsView;
        }
        interaction.OpenSettings();
        ApplyInteraction(animate: false);
        if (!IsActive)
            Activate();
        SettingsOverlay.IsOpen = true;
        QueueSettingsFocus();
    }

    private void QueueSettingsFocus() => Dispatcher.BeginInvoke(() =>
    {
        if (SettingsOverlay.IsOpen && !allowClose)
            settingsView?.FocusFirstControl();
    }, DispatcherPriority.Input);

    private void SettingsOverlayClosed(object? sender, EventArgs e)
    {
        if (interaction.IsSettingsOpen && !SettingsOverlay.IsOpen && !reanchoringPopup && !allowClose)
            CloseSettings();
    }

    private void CloseSettings(bool restoreKeyboardFocus = false)
    {
        interaction.CloseSettings();
        ApplyInteraction(animate: false);
        if (restoreKeyboardFocus && interaction.IsVisible)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!SettingsOverlay.IsOpen && IsVisible)
                    SettingsButton.Focus();
            }, DispatcherPriority.Input);
        }
    }

    private void ArmDrag(object sender, MouseButtonEventArgs e)
    {
        if (!interaction.IsVisible || e.ClickCount > 1)
            return;

        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        dragDownX = Forms.Cursor.Position.X;
        dragOffset = dragDownX - (physicalLeft + Width * dpi / 2);
        dragArmed = CaptureMouse();
        e.Handled = dragArmed;
    }

    private void MoveDrag(object sender, MouseEventArgs e)
    {
        if (!dragArmed || e.LeftButton != MouseButtonState.Pressed)
            return;

        var x = Forms.Cursor.Position.X;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (!interaction.IsDragging)
        {
            if (Math.Abs(x - dragDownX) < SystemParameters.MinimumHorizontalDragDistance * dpi)
                return;
            interaction.BeginDrag();
        }

        var physicalNotch = Math.Max(1, (int)Math.Round(NotchWidth * dpi));
        dragPosition = DisplayTopology.GetPosition(display, physicalNotch, x - dragOffset);
        ApplyInteraction(animate: false);
        e.Handled = true;
    }

    private async void FinishDrag(object sender, MouseButtonEventArgs e)
    {
        if (!dragArmed)
            return;

        dragArmed = false;
        ReleaseMouseCapture();
        if (interaction.IsDragging)
        {
            interaction.EndDrag();
            var position = dragPosition;
            dragPosition = null;
            var save = position is { } value ? model.SaveNotchPositionAsync(value, display.Id) : Task.CompletedTask;
            ApplyInteraction(animate: false);
            await save;
        }
        else
        {
            if (!interaction.IsExpanded && IsMouseOver)
                OpenGrip(this, e);
            else
                QueueHover();
        }
        e.Handled = true;
    }

    private void CancelDrag(object sender, MouseEventArgs e)
    {
        if (!dragArmed)
            return;
        dragArmed = false;
        dragPosition = null;
        if (interaction.IsDragging)
            interaction.EndDrag();
        ApplyInteraction(animate: false);
    }

    private async void ToggleProvider(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ProviderCardViewModel card })
        {
            var save = model.ToggleSectionAsync(card);
            ApplyInteraction(animate: false);
            await save;
        }
    }

    private void ProviderRefresh(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ProviderCardViewModel card })
            model.RequestRefresh(card);
    }

    private void GlobalRefresh(object sender, RoutedEventArgs e) => model.RequestRefresh(null);
    private void OpenUpdate(object sender, RoutedEventArgs e) => model.OpenUpdateConfirmation();
    private void CancelUpdate(object sender, RoutedEventArgs e) => model.ConfirmUpdate(false);
    private void ConfirmUpdate(object sender, RoutedEventArgs e) => model.ConfirmUpdate(true);
    private void DeclineConnection(object sender, RoutedEventArgs e) => model.FinishConnectionConsent(false);
    private void AcceptConnection(object sender, RoutedEventArgs e) => model.FinishConnectionConsent(true);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
