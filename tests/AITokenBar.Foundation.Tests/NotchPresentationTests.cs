using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ShapePath = System.Windows.Shapes.Path;
using System.Windows.Threading;
using AITokenBar.App.ViewModels;
using AITokenBar.App.Views;
using AITokenBar.App.Windows;
using AITokenBar.Core.Providers;
using AITokenBar.Core.Settings;

namespace AITokenBar.Foundation.Tests;

internal static class NotchPresentationTests
{
    private static readonly DateTimeOffset Observation = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(ProductionPresentationStaysDisconnected), ProductionPresentationStaysDisconnected),
        (nameof(QuotaRenderingUsesKnownDataAndPreferences), QuotaRenderingUsesKnownDataAndPreferences),
        (nameof(AntigravityGroupsRecognizedWindows), AntigravityGroupsRecognizedWindows),
        (nameof(UpdateConsentAndRetryRemainDistinct), UpdateConsentAndRetryRemainDistinct),
        (nameof(WpfReferenceStatesAcrossLanguagesAndThemes), WpfReferenceStatesAcrossLanguagesAndThemes)
    ];

    private static async Task ProductionPresentationStaysDisconnected()
    {
        using var paths = new TemporarySettings();
        await paths.Open().SaveAsync(new AppSettings { Sections = new SectionPreferences(Codex: true) });
        using var model = await CreateModelAsync(paths);
        Assert.Equal(3, model.Providers.Count);
        Assert.True(model.Providers.All(card => !card.IsExpanded && card.Rows.Count == 0 && card.LastSuccessful is null
            && card.StatusText == "Not connected"));
        await model.ToggleSectionAsync(model.Providers[0]);
        Assert.True(!model.Providers[0].IsExpanded);
        Assert.True(!model.CanRefresh && !model.CanManageConnections && !model.CanCheckUpdates);
        model.OpenUpdateConfirmation();
        Assert.Equal(UpdateVisualState.Idle, model.UpdateState);
    }

    private static async Task QuotaRenderingUsesKnownDataAndPreferences()
    {
        using var paths = new TemporarySettings();
        using var model = await CreateModelAsync(paths);
        var card = model.Providers[0];
        var state = new ProviderState(card.Id).SetAvailability(ProviderAvailability.Available).BeginRefresh();
        var snapshot = new ProviderSnapshot(card.Id, Observation,
        [
            new QuotaWindow("five-hour", "QuotaFiveHour", 78, Observation.AddHours(1)),
            new QuotaWindow("weekly", "QuotaWeekly", null)
        ]);
        state = state.CompleteRefresh(state.RefreshSequence, snapshot).BeginRefresh();
        model.PresentProvider(state.FailRefresh(state.RefreshSequence));
        Assert.True(card.IsStale && card.StatusText is not null && card.LastSuccessful is not null);
        Assert.Equal("78%", card.Rows[0].Percent);
        Assert.Equal<double?>(78.0, card.Rows[0].Fill);
        Assert.True(card.Rows[0].ResetTooltip is not null && card.Rows[0].Reset is null);
        Assert.Equal("—", card.Rows[1].Percent);
        Assert.True(!card.Rows[1].HasQuota);
        await model.ApplyAsync(model.Settings with
        {
            Language = AppLanguage.Turkish, QuotaDisplay = QuotaDisplay.Used, ResetTimeDisplay = ResetTimeDisplay.Always
        });
        Assert.Equal("5 saatlik kota · Kullanılan", card.Rows[0].Label);
        Assert.Equal("%22", card.Rows[0].Percent);
        Assert.Equal("%10", model.ThresholdChoices.Single(choice => Equals(choice.Value, 10)).Label);
        Assert.Equal<double?>(22.0, card.Rows[0].Fill);
        Assert.True(card.Rows[0].ResetTooltip is null && card.Rows[0].Reset is not null);
        await model.ApplyAsync(model.Settings with { ResetTimeDisplay = ResetTimeDisplay.Hidden });
        Assert.True(card.Rows[0].ResetTooltip is null && card.Rows[0].Reset is null);
    }

    private static async Task AntigravityGroupsRecognizedWindows()
    {
        using var paths = new TemporarySettings();
        using var model = await CreateModelAsync(paths);
        var state = new ProviderState(ProviderId.Antigravity).SetAvailability(ProviderAvailability.Available).BeginRefresh();
        var snapshot = new ProviderSnapshot(state.Provider, Observation,
        [
            new QuotaWindow("partner-week", "QuotaPartnerWeekly", 81),
            new QuotaWindow("future-type", "ProviderFutureKey", 66),
            new QuotaWindow("gemini-week", "QuotaGeminiWeekly", 82)
        ]);
        model.PresentProvider(state.CompleteRefresh(state.RefreshSequence, snapshot));
        var rows = model.Providers[2].Rows;
        Assert.Equal(2, rows.Count);
        Assert.Equal("Gemini", rows[0].GroupLabel);
        Assert.Equal("Claude & GPT", rows[1].GroupLabel);
    }

    private static async Task UpdateConsentAndRetryRemainDistinct()
    {
        using var paths = new TemporarySettings();
        var foundation = new FoundationViewModel(paths.Open(), CultureInfo.GetCultureInfo("en-US"));
        await foundation.InitializeAsync();
        var operations = 0;
        using var model = new NotchViewModel(foundation, runUpdate: () => operations++);
        model.SetUpdateState(UpdateVisualState.Failed);
        model.OpenUpdateConfirmation();
        model.ConfirmUpdate(false);
        Assert.Equal(UpdateVisualState.Failed, model.UpdateState);
        Assert.Equal(0, operations);
        model.OpenUpdateConfirmation();
        model.ConfirmUpdate(true);
        Assert.Equal(1, operations);
    }

    private static Task WpfReferenceStatesAcrossLanguagesAndThemes()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AITokenBar;component/Views/NotchStyles.xaml")
            });
            app.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await CheckReferenceStatesAsync();
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
                finally
                {
                    app.Shutdown();
                }
            });
            app.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(25));
    }

    private static async Task CheckReferenceStatesAsync()
    {
        using var paths = new TemporarySettings();
        using var model = await CreateModelAsync(paths, refresh: static _ => { }, connection: static (_, _) => { });
        using var preview = await CreateModelAsync(paths);
        await model.ApplyAsync(model.Settings with { NotchHidden = true, AnimationEnabled = false });
        var window = new NotchWindow(model);
        var windowClosed = false;
        try
        {
            Assert.True(!window.IsVisible);
            window.ShowInitialState();
            Assert.True(!window.IsVisible);
            await window.RevealIfHiddenAsync();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var grip = Find<FrameworkElement>(window, "NotchGrip");
            var content = Find<FrameworkElement>(window, "PanelContent");
            var overlay = Find<Popup>(window, "SettingsOverlay");
            Assert.True(overlay.Child is null);
            Assert.True(grip.IsVisible && !content.IsVisible && !overlay.IsOpen);
            Assert.True(UIElementAutomationPeer.CreatePeerForElement(grip)?.GetPattern(PatternInterface.Invoke) is not null);
            Assert.True(!overlay.StaysOpen);
            Assert.Equal(120.0, window.Width);
            Assert.Equal(24.0, window.Height);

            var surface = (FrameworkElement)window.Content;
            var primary = DisplayTopology.Select(DisplayTopology.GetDisplays(), null);
            var dpi = VisualTreeHelper.GetDpi(window);
            var origin = surface.PointToScreen(new Point());
            var expectedLeft = DisplayTopology.GetLeft(primary, (int)Math.Round(120 * dpi.DpiScaleX), 0.5);
            Assert.True(Math.Abs(origin.X - expectedLeft) <= 1 && Math.Abs(origin.Y - primary.Bounds.Top) <= 1);
            var pin = Find<ToggleButton>(window, "PinButton");
            foreach (var language in new[] { AppLanguage.English, AppLanguage.Turkish })
            {
                foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
                {
                    await model.ApplyAsync(model.Settings with { Language = language, Theme = theme });
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var prefix = $"{language}-{theme}".ToLowerInvariant();
                    VisualEvidence.Capture(prefix + "-closed", surface);
                    pin.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, pin));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.True(content.IsVisible && !grip.IsVisible);
                    Assert.Equal(360.0, window.Width);
                    var panelHeight = window.Height;
                    VisualEvidence.Capture(prefix + "-expanded", surface);
                    window.ShowSettingsFromTray();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var settings = overlay.Child as SettingsPanel ?? throw new InvalidOperationException("Settings was not created.");
                    Assert.True(overlay.IsOpen && settings.IsVisible && content.IsVisible);
                    Assert.Equal(model.Strings.Culture.IetfLanguageTag, window.Language.IetfLanguageTag);
                    Assert.Equal(window.Language.IetfLanguageTag, settings.Language.IetfLanguageTag);
                    Assert.Equal(360.0, window.Width);
                    Assert.Equal(panelHeight, window.Height);
                    await CheckConnectionTooltipsAsync(settings, model, preview, language);
                    VisualEvidence.Capture(prefix + "-settings", surface, settings);
                    var refresh = Find<ComboBox>(settings, "RefreshPicker");
                    var themePicker = Find<ComboBox>(settings, "ThemePicker");
                    Assert.Equal(5, refresh.Items.Count);
                    Assert.Equal(3, themePicker.Items.Count);
                    Assert.Equal<object>(5, refresh.SelectedValue);
                    refresh.IsDropDownOpen = true;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.True(overlay.IsOpen && refresh.IsDropDownOpen);
                    var refreshPopup = FindPart<Popup>(refresh);
                    Assert.True(refreshPopup.IsOpen);
                    VisualEvidence.Capture(prefix + "-refresh-dropdown", surface, settings, (FrameworkElement)refreshPopup.Child);
                    themePicker.IsDropDownOpen = true;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.True(overlay.IsOpen && themePicker.IsDropDownOpen && !refresh.IsDropDownOpen);
                    var themePopup = FindPart<Popup>(themePicker);
                    Assert.True(themePopup.IsOpen);
                    VisualEvidence.Capture(prefix + "-theme-dropdown", surface, settings, (FrameworkElement)themePopup.Child);
                    Assert.Equal(panelHeight, window.Height);
                    Assert.True(SendEscape(settings));
                    Assert.True(overlay.IsOpen && !themePicker.IsDropDownOpen);
                    refresh.SelectedValue = 10;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    await model.FlushAsync();
                    Assert.Equal(10, model.Settings.RefreshIntervalMinutes);
                    Assert.Equal(10, (await paths.Open().LoadAsync()).Settings.RefreshIntervalMinutes);
                    refresh.SelectedValue = 5;
                    await model.FlushAsync();
                    Assert.Equal(5, model.Settings.RefreshIntervalMinutes);
                    var oldOwnerX = surface.PointToScreen(new Point()).X;
                    var oldSettingsX = settings.PointToScreen(new Point()).X;
                    await model.ApplyAsync(model.Settings with { NotchHorizontalPosition = 0.62 });
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var ownerShift = surface.PointToScreen(new Point()).X - oldOwnerX;
                    var settingsShift = settings.PointToScreen(new Point()).X - oldSettingsX;
                    Assert.True(overlay.IsOpen && Math.Abs(ownerShift) > 4 && Math.Abs(ownerShift - settingsShift) <= 3);
                    await model.ApplyAsync(model.Settings with { NotchHorizontalPosition = 0.5 });
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.True(SendEscape(settings));
                    Assert.True(!overlay.IsOpen && content.IsVisible);
                    await window.ToggleHiddenAsync();
                    // Pin remains a session preference even while the notch is hidden.
                    pin.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, pin));
                    await window.RevealIfHiddenAsync();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.True(grip.IsVisible && !content.IsVisible);
                }
            }

            pin.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, pin));
            foreach (var card in model.Providers)
            {
                var state = new ProviderState(card.Id).SetAvailability(ProviderAvailability.Available).BeginRefresh();
                model.PresentProvider(state.CompleteRefresh(state.RefreshSequence, DesignSnapshot(card.Id)));
                await model.ToggleSectionAsync(card);
            }
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(8, Descendants<ProgressBar>(content).Count(bar => bar.IsVisible));
            var expectedHeight = window.Height;
            if (expectedHeight >= 600)
                throw new InvalidOperationException($"Expanded reference height was {expectedHeight} DIPs.");
            foreach (var resetDisplay in new[] { ResetTimeDisplay.Always, ResetTimeDisplay.Hidden, ResetTimeDisplay.Hover })
            {
                await model.ApplyAsync(model.Settings with { ResetTimeDisplay = resetDisplay });
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(expectedHeight, window.Height);
            }
            Assert.True(Descendants<ProgressBar>(content).Any(bar => bar.IsVisible
                && !string.IsNullOrEmpty(AutomationProperties.GetHelpText(bar))));
            VisualEvidence.Capture("turkish-dark-synthetic-quotas", surface);

            var codex = model.Providers[0];
            var refreshState = codex.State.BeginRefresh();
            model.PresentProvider(refreshState);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var spinner = Application.Current.FindResource("Spinner");
            Assert.Equal(1, Descendants<ShapePath>(content).Count(path => path.IsVisible && ReferenceEquals(path.Style, spinner)));
            Assert.True(!codex.CanRefresh && model.Providers[1].CanRefresh);
            model.PresentProvider(refreshState.FailRefresh(refreshState.RefreshSequence));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(Descendants<ProgressBar>(content).Where(bar => bar.IsVisible).Any(bar =>
                bar.Template.FindName("PART_Indicator", bar) is Border { Opacity: 0.48 }));
            Assert.True(codex.IsStale && codex.LastSuccessful is not null);

            window.ShowSettingsFromTray();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var aboutSettings = overlay.Child as SettingsPanel ?? throw new InvalidOperationException("Settings was not created.");
            Find<Expander>(aboutSettings, "AboutExpander").IsExpanded = true;
            var repository = aboutSettings.FindName("RepositoryLink") as Hyperlink;
            var issues = aboutSettings.FindName("IssuesLink") as Hyperlink;
            Assert.Equal(model.RepositoryUrl, repository?.NavigateUri);
            Assert.Equal(model.IssuesUrl, issues?.NavigateUri);
            overlay.IsOpen = false;
            window.ShowInitialState();
            Assert.True(!overlay.IsOpen);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(!overlay.IsOpen && content.IsVisible);

            model.SetUpdateState(UpdateVisualState.Available);
            model.OpenUpdateConfirmation();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(Descendants<Button>(content).Any(button => button.IsVisible && Equals(button.Content, "Güncelle")));
            VisualEvidence.Capture("turkish-dark-update-consent", surface);
            model.SetUpdateState(UpdateVisualState.Updating);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(Descendants<TextBlock>(content).Any(text => text.IsVisible && text.Text == model.Strings["Updating"]));
            model.SetUpdateState(UpdateVisualState.Failed);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(Descendants<Button>(content).Any(button => button.IsVisible && Equals(button.Content, model.Strings["Retry"])));
            model.PresentProvider(model.Providers[1].State.SetAvailability(ProviderAvailability.ConsentRequired));
            model.RequestConnection(model.Providers[1]);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(model.ConsentProvider == model.Providers[1]);
            Assert.True(Descendants<TextBlock>(content).Any(text => text.IsVisible && text.Text == model.ConsentTitle));
            model.FinishConnectionConsent(false);

            var closeCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.ExitRequested += (_, _) => window.CloseForExit();
            window.Closed += (_, _) =>
            {
                windowClosed = true;
                closeCompleted.SetResult();
            };
            window.Close();
            await closeCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(windowClosed);
        }
        finally
        {
            if (!windowClosed)
                window.CloseForExit();
        }
    }

    private static async Task CheckConnectionTooltipsAsync(SettingsPanel settings, NotchViewModel model,
        NotchViewModel preview, AppLanguage language)
    {
        await preview.ApplyAsync(preview.Settings with { Language = language, Theme = model.Settings.Theme });
        settings.DataContext = preview;
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var buttons = Descendants<Button>(settings)
                .Where(button => button.Tag is ProviderCardViewModel)
                .ToDictionary(button => ((ProviderCardViewModel)button.Tag).Id);
            Assert.Equal(3, buttons.Count);
            var messages = new[]
            {
                (ProviderId.Codex, language == AppLanguage.Turkish ? "oturumunun yeniden kullanımı" : "sign-in reuse"),
                (ProviderId.ClaudeCode, language == AppLanguage.Turkish ? "Git Bash ve PowerShell" : "Git Bash and PowerShell"),
                (ProviderId.Antigravity, language == AppLanguage.Turkish ? "kota grupları" : "quota groups")
            };
            foreach (var (provider, expected) in messages)
            {
                var button = buttons[provider];
                Assert.True(!button.IsEnabled && ToolTipService.GetShowOnDisabled(button));
                Assert.True(button.ToolTip is string tooltip && tooltip.Contains(expected, StringComparison.Ordinal));
                Assert.Equal(button.ToolTip, AutomationProperties.GetHelpText(button));
            }
        }
        finally
        {
            settings.DataContext = model;
        }

        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var available = Descendants<Button>(settings).Where(button => button.Tag is ProviderCardViewModel).ToArray();
        Assert.Equal(2, available.Count(button => button.IsEnabled && button.ToolTip is null
            && string.IsNullOrEmpty(AutomationProperties.GetHelpText(button))));
        Assert.True(available.Single(button => ((ProviderCardViewModel)button.Tag).Id == ProviderId.Codex).IsEnabled == false);
    }

    private static T Find<T>(FrameworkElement root, string name) where T : class =>
        root.FindName(name) as T ?? throw new InvalidOperationException($"WPF control '{name}' was not found.");

    private static T FindPart<T>(ComboBox picker) where T : class =>
        picker.Template.FindName("PART_Popup", picker) as T ?? throw new InvalidOperationException("Picker popup was not found.");

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
                yield return match;
            foreach (var descendant in Descendants<T>(child))
                yield return descendant;
        }
    }

    private static ProviderSnapshot DesignSnapshot(ProviderId provider)
    {
        var reset = Observation.AddHours(1);
        QuotaWindow[] windows = provider switch
        {
            ProviderId.Codex => [new("5h", "QuotaFiveHour", 78, reset), new("weekly", "QuotaWeekly", 62)],
            ProviderId.ClaudeCode => [new("5h", "QuotaFiveHour", 85, reset), new("weekly", "QuotaWeekly", 45)],
            _ => [new("g5h", "QuotaGeminiFiveHour", 72, reset), new("gw", "QuotaGeminiWeekly", 54),
                  new("p5h", "QuotaPartnerFiveHour", 45, reset), new("pw", "QuotaPartnerWeekly", 32)]
        };
        return new(provider, Observation, windows);
    }

    private static bool SendEscape(SettingsPanel settings)
    {
        var source = PresentationSource.FromVisual(settings)
            ?? throw new InvalidOperationException("Settings has no WPF presentation source.");
        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        settings.RaiseEvent(escape);
        return escape.Handled;
    }

    private static async Task<NotchViewModel> CreateModelAsync(TemporarySettings paths,
        Action<ProviderId?>? refresh = null, Action<ProviderId, bool>? connection = null)
    {
        var foundation = new FoundationViewModel(paths.Open(), CultureInfo.GetCultureInfo("en-US"));
        await foundation.InitializeAsync();
        return new NotchViewModel(foundation, refresh: refresh, connection: connection);
    }
}
