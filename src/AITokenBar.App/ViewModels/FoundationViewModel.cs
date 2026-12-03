using System.ComponentModel;
using System.Globalization;
using AITokenBar.App.Localization;
using AITokenBar.Core.Runtime;
using AITokenBar.Core.Settings;

namespace AITokenBar.App.ViewModels;

public sealed class FoundationViewModel : INotifyPropertyChanged
{
    private readonly SettingsStore store;
    private readonly CultureInfo systemCulture;
    private readonly LocalErrorLog? errorLog;
    private int editRevision;

    public FoundationViewModel(SettingsStore store, CultureInfo systemCulture, LocalErrorLog? errorLog = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(systemCulture);
        this.store = store;
        this.systemCulture = systemCulture;
        this.errorLog = errorLog;
        Strings = new AppStrings(Settings.Language, systemCulture);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public AppSettings Settings { get; private set; } = new();
    public AppStrings Strings { get; private set; }
    public SettingsStatus PersistenceStatus { get; private set; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var result = await store.LoadAsync(cancellationToken);
        UpdateSettings(result.Settings);
        UpdatePersistenceStatus(result.Status);
        if (errorLog is not null)
        {
            await errorLog.PruneAsync();
            if (result.Status == SettingsStatus.Unavailable)
                await errorLog.RecordAsync(LocalError.SettingsUnavailable);
            if (result.Status == SettingsStatus.DefaultsAfterInvalid)
                await errorLog.RecordAsync(LocalError.InvalidSettingsDefaultsUsed);
        }
    }

    public async Task ApplySettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cancellationToken.ThrowIfCancellationRequested();
        var revision = ++editRevision;
        if (!settings.IsValid())
        {
            UpdatePersistenceStatus(SettingsStatus.InvalidSettings);
            return;
        }

        // Queue the write before a property-change handler can apply another edit.
        var save = store.SaveAsync(settings, cancellationToken);
        UpdateSettings(settings);
        var result = await save;
        if (revision == editRevision)
            UpdatePersistenceStatus(result);
        if (result == SettingsStatus.Unavailable && errorLog is not null)
            await errorLog.RecordAsync(LocalError.SettingsUnavailable);
    }

    private void UpdateSettings(AppSettings settings)
    {
        if (Settings == settings)
            return;

        var languageChanged = Settings.Language != settings.Language;
        Settings = settings;
        if (languageChanged)
            Strings = new AppStrings(settings.Language, systemCulture);

        Notify(nameof(Settings));
        if (languageChanged)
            Notify(nameof(Strings));
    }

    private void UpdatePersistenceStatus(SettingsStatus status)
    {
        if (PersistenceStatus == status)
            return;

        PersistenceStatus = status;
        Notify(nameof(PersistenceStatus));
    }

    private void Notify(string propertyName) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
