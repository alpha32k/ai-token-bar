using System.Globalization;
using System.IO;
using System.Windows;
using AITokenBar.App.ViewModels;
using AITokenBar.App.Views;
using AITokenBar.App.Windows;
using AITokenBar.Core.Runtime;
using AITokenBar.Core.Settings;

namespace AITokenBar.App;

public partial class App : Application
{
    private SingleInstanceGate? instance;
    private NotchViewModel? model;
    private NotchWindow? window;
    private TrayMenu? tray;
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

        model = new NotchViewModel(foundation);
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
        window.ShowInitialState();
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
        if (model is not null)
            await model.PrepareToExitAsync();
        window?.CloseForExit();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        model?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }
}
