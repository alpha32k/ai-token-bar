using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Windows;
using AITokenBar.App.ViewModels;
using AITokenBar.App.Views;
using AITokenBar.App.Windows;
using AITokenBar.Core.Providers;
using AITokenBar.Core.Runtime;
using AITokenBar.Core.Settings;
using Microsoft.Win32;

namespace AITokenBar.App;

public partial class App : Application
{
    private SingleInstanceGate? instance;
    private NotchViewModel? model;
    private NotchWindow? window;
    private TrayMenu? tray;
    private ProviderRuntime? providerRuntime;
    private bool runtimeEventsAttached;
    private bool exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        instance = SingleInstanceGate.Open("AITokenBar");
        if (!instance.IsPrimary)
        {
            instance.RequestReveal();
            Shutdown();
            return;
        }

        var profileDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(profileDirectory))
        {
            Shutdown(1);
            return;
        }

        var directory = Path.Combine(profileDirectory, "AITokenBar");
        var foundation = new FoundationViewModel(new SettingsStore(directory), CultureInfo.CurrentUICulture,
            new LocalErrorLog(Path.Combine(directory, "logs")));
        await foundation.InitializeAsync();

        // Live adapters are composed only after their authorization and compatibility gates pass.
        var runtime = new ProviderRuntime([], action => Dispatcher.BeginInvoke(action));
        providerRuntime = runtime;
        Action<ProviderId?>? refresh = runtime.HasProviders ? id => _ = runtime.ManualRefreshAsync(id) : null;
        model = new NotchViewModel(foundation, refresh: refresh);
        window = new NotchWindow(model);
        MainWindow = window;
        window.ExitRequested += RequestExit;
        tray = new TrayMenu(model.Strings, model.Settings.NotchHidden);
        tray.ExitRequested += RequestExit;
        tray.SettingsRequested += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!exiting)
                window.ShowSettingsFromTray();
        });
        tray.ToggleHiddenRequested += async (_, _) =>
        {
            if (!exiting)
                await window.ToggleHiddenAsync();
        };
        model.PropertyChanged += (_, _) => tray.Update(model.Strings, model.Settings.NotchHidden);
        instance.RevealRequested += (_, _) => Dispatcher.BeginInvoke(RevealWindow);
        if (runtime.HasProviders)
        {
            window.PanelOpened += PanelOpened;
            SystemEvents.PowerModeChanged += PowerModeChanged;
            NetworkChange.NetworkAvailabilityChanged += NetworkAvailabilityChanged;
            runtimeEventsAttached = true;
            runtime.Start(model, tray.ShowLowQuota, NetworkInterface.GetIsNetworkAvailable());
        }
        window.ShowInitialState();
    }

    private void PanelOpened(object? sender, EventArgs e)
    {
        if (!exiting && providerRuntime is { } runtime)
            _ = runtime.PanelOpenedAsync();
    }

    private void PowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!exiting && providerRuntime is { } runtime)
                    _ = runtime.ResumeAsync(NetworkInterface.GetIsNetworkAvailable());
            });
        }
    }

    private void NetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!exiting && providerRuntime is { } runtime)
                _ = runtime.NetworkChangedAsync(e.IsAvailable);
        });
    }

    private async void RevealWindow()
    {
        if (!exiting && window is not null)
            await window.RevealIfHiddenAsync();
    }

    private async void RequestExit(object? sender, EventArgs e)
    {
        if (exiting)
            return;
        exiting = true;
        DetachRuntimeEvents();
        if (providerRuntime is { } runtime)
            await runtime.StopAsync();
        if (model is not null)
            await model.PrepareToExitAsync();
        window?.CloseForExit();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        exiting = true;
        DetachRuntimeEvents();
        providerRuntime?.StopAsync().GetAwaiter().GetResult();
        tray?.Dispose();
        model?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }

    private void DetachRuntimeEvents()
    {
        if (!runtimeEventsAttached)
            return;

        window!.PanelOpened -= PanelOpened;
        SystemEvents.PowerModeChanged -= PowerModeChanged;
        NetworkChange.NetworkAvailabilityChanged -= NetworkAvailabilityChanged;
        runtimeEventsAttached = false;
    }
}
