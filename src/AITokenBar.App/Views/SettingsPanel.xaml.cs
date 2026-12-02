using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Navigation;
using System.Windows.Threading;
using AITokenBar.App.ViewModels;
using AITokenBar.Core.Settings;

namespace AITokenBar.App.Views;

public partial class SettingsPanel : UserControl
{
    private ComboBox? openPicker;
    private bool syncingSelections;
    private bool syncQueued;

    public SettingsPanel()
    {
        InitializeComponent();
        AddHandler(Mouse.PreviewMouseDownOutsideCapturedElementEvent, new MouseButtonEventHandler(CapturedOutsideClick), true);
        DataContextChanged += SettingContextChanged;
        Loaded += (_, _) => QueueSelectionSync();
    }

    public event EventHandler? ExitRequested;
    public event EventHandler? ConnectionRequested;
    public event MouseButtonEventHandler? OutsideDropdownPressed;

    public bool IsDropdownOpen => openPicker?.IsDropDownOpen == true;

    public void CloseDropdown()
    {
        if (openPicker is not null)
            openPicker.IsDropDownOpen = false;
    }

    public void FocusFirstControl() => StartupToggle.Focus();

    private void SettingContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is NotchViewModel oldModel)
            PropertyChangedEventManager.RemoveHandler(oldModel, SettingChanged, string.Empty);
        if (e.NewValue is NotchViewModel newModel)
            PropertyChangedEventManager.AddHandler(newModel, SettingChanged, string.Empty);
        QueueSelectionSync();
    }

    private void SettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NotchViewModel.Settings) or nameof(NotchViewModel.Strings) or nameof(NotchViewModel.MonitorChoices))
            QueueSelectionSync();
    }

    private void QueueSelectionSync()
    {
        if (syncQueued)
            return;
        syncQueued = true;
        Dispatcher.BeginInvoke(SyncSelections, DispatcherPriority.Loaded);
    }

    private void SyncSelections()
    {
        syncQueued = false;
        if (DataContext is not NotchViewModel model)
            return;
        syncingSelections = true;
        try
        {
            var settings = model.Settings;
            ThresholdPicker.SelectedValue = settings.LowQuotaThresholdPercent;
            RefreshPicker.SelectedValue = settings.RefreshIntervalMinutes;
            ThemePicker.SelectedValue = settings.Theme;
            LanguagePicker.SelectedValue = settings.Language;
            QuotaPicker.SelectedValue = settings.QuotaDisplay;
            ResetPicker.SelectedValue = settings.ResetTimeDisplay;
            MonitorPicker.SelectedValue = model.EffectiveMonitorId;
        }
        finally
        {
            syncingSelections = false;
        }
    }

    private async void TogglePreference(object sender, RoutedEventArgs e)
    {
        if (DataContext is not NotchViewModel model || sender is not CheckBox toggle)
            return;

        var enabled = toggle.IsChecked == true;
        if (ReferenceEquals(toggle, RememberToggle))
        {
            await model.SetRememberSectionsAsync(enabled);
            return;
        }

        var settings = model.Settings;
        var updated = toggle.Name switch
        {
            nameof(StartupToggle) => settings with { StartupEnabled = enabled },
            nameof(LowQuotaToggle) => settings with { LowQuotaEnabled = enabled },
            nameof(AnimationToggle) => settings with { AnimationEnabled = enabled },
            _ => settings
        };
        await model.ApplyAsync(updated);
    }

    private async void SelectPreference(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || syncingSelections || DataContext is not NotchViewModel model || sender is not ComboBox picker
            || picker.SelectedItem is not SettingChoice choice)
            return;

        var settings = model.Settings;
        var updated = (picker.Name, choice.Value) switch
        {
            (nameof(ThresholdPicker), int threshold) => settings with { LowQuotaThresholdPercent = threshold },
            (nameof(RefreshPicker), int interval) => settings with { RefreshIntervalMinutes = interval },
            (nameof(ThemePicker), AppTheme theme) => settings with { Theme = theme },
            (nameof(LanguagePicker), AppLanguage language) => settings with { Language = language },
            (nameof(QuotaPicker), QuotaDisplay quota) => settings with { QuotaDisplay = quota },
            (nameof(ResetPicker), ResetTimeDisplay reset) => settings with { ResetTimeDisplay = reset },
            (nameof(MonitorPicker), string monitor) when monitor != model.EffectiveMonitorId => settings with { SelectedMonitorId = monitor },
            _ => settings
        };
        await model.ApplyAsync(updated);
    }

    private void PickerOpened(object sender, EventArgs e)
    {
        var picker = (ComboBox)sender;
        if (openPicker is not null && openPicker != picker)
            openPicker.IsDropDownOpen = false;
        openPicker = picker;
    }

    private void PickerClosed(object sender, EventArgs e)
    {
        if (!ReferenceEquals(openPicker, sender))
            return;
        openPicker = null;
    }

    private void CapturedOutsideClick(object sender, MouseButtonEventArgs e)
    {
        if (IsDropdownOpen)
            OutsideDropdownPressed?.Invoke(this, e);
    }

    private async void ResetPosition(object sender, RoutedEventArgs e)
    {
        if (DataContext is NotchViewModel model)
            await model.SaveNotchPositionAsync(0.5, model.EffectiveMonitorId);
    }

    private void ConnectionClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is NotchViewModel model && sender is Button { Tag: ProviderCardViewModel provider })
        {
            model.RequestConnection(provider);
            if (model.ConsentProvider is not null)
                ConnectionRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void CheckUpdates(object sender, RoutedEventArgs e) => (DataContext as NotchViewModel)?.RequestUpdateCheck();

    private void OpenAboutLink(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        if (DataContext is not NotchViewModel model || (e.Uri != model.RepositoryUrl && e.Uri != model.IssuesUrl))
            return;

        try
        {
            using var browser = Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            AboutLinkError.Visibility = Visibility.Collapsed;
        }
        catch (Win32Exception)
        {
            AboutLinkError.Visibility = Visibility.Visible;
        }
    }

    private void ExitClick(object sender, RoutedEventArgs e) => ExitRequested?.Invoke(this, EventArgs.Empty);
}
