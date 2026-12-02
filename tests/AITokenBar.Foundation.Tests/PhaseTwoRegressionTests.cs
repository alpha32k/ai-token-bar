using System.Drawing;
using System.Globalization;
using AITokenBar.App.ViewModels;
using AITokenBar.App.Windows;
using AITokenBar.Core.Providers;
using AITokenBar.Core.Settings;

namespace AITokenBar.Foundation.Tests;

internal static class PhaseTwoRegressionTests
{
    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(UnrecognizedQuotaShowsUnavailable), UnrecognizedQuotaShowsUnavailable),
        (nameof(UnavailableProviderKeepsRememberedExpansion), UnavailableProviderKeepsRememberedExpansion),
        (nameof(QuotaActionsReflectAvailableCallbacks), QuotaActionsReflectAvailableCallbacks),
        (nameof(NotchPositionSavesMonitorAndOffsetTogether), NotchPositionSavesMonitorAndOffsetTogether),
        (nameof(ExitDrainsAcceptedSavesAndFreezesEdits), ExitDrainsAcceptedSavesAndFreezesEdits)
    ];

    private static async Task UnrecognizedQuotaShowsUnavailable()
    {
        using var paths = new TemporarySettings();
        using var model = new NotchViewModel(await CreateFoundationAsync(paths));
        var card = model.Providers[2];
        var waiting = new ProviderState(card.Id).SetAvailability(ProviderAvailability.Available);
        model.PresentProvider(waiting);
        Assert.True(card.ShowsUnavailableValue);
        var request = waiting.BeginRefresh();
        var sample = new ProviderSnapshot(card.Id, DateTimeOffset.UnixEpoch, [new("unknown", "FutureKey", 50)]);
        model.PresentProvider(request.CompleteRefresh(request.RefreshSequence, sample));
        Assert.True(card.ShowsUnavailableValue && card.LastSuccessful is null && card.Rows.Count == 0);
        Assert.Equal("Quota unavailable", card.StatusText);

        var codex = new ProviderState(ProviderId.Codex).SetAvailability(ProviderAvailability.Available).BeginRefresh();
        var known = new ProviderSnapshot(codex.Provider, DateTimeOffset.UnixEpoch, [new("known", "QuotaFiveHour", 75)]);
        model.PresentProvider(codex.CompleteRefresh(codex.RefreshSequence, known));
        Assert.Equal(2, model.Providers[0].Rows.Count);
        Assert.Equal("—", model.Providers[0].Rows[1].Percent);
    }

    private static async Task UnavailableProviderKeepsRememberedExpansion()
    {
        using var paths = new TemporarySettings();
        using var model = new NotchViewModel(await CreateFoundationAsync(paths));
        var claude = new ProviderState(ProviderId.ClaudeCode).SetAvailability(ProviderAvailability.Available);
        var codex = new ProviderState(ProviderId.Codex).SetAvailability(ProviderAvailability.Available);
        model.PresentProvider(claude);
        model.PresentProvider(codex);
        await model.ToggleSectionAsync(model.Providers[1]);
        model.PresentProvider(claude.SetAvailability(ProviderAvailability.ConsentRequired));
        Assert.True(!model.Providers[1].IsExpanded);
        await model.ToggleSectionAsync(model.Providers[0]);
        Assert.True((await paths.Open().LoadAsync()).Settings.Sections.ClaudeCode);
        model.PresentProvider(claude);
        Assert.True(model.Providers[1].IsExpanded);
    }

    private static async Task QuotaActionsReflectAvailableCallbacks()
    {
        using var paths = new TemporarySettings();
        var foundation = await CreateFoundationAsync(paths);
        var waiting = new ProviderState(ProviderId.ClaudeCode).SetAvailability(ProviderAvailability.Available);
        using var preview = new NotchViewModel(foundation);
        preview.PresentProvider(waiting);
        Assert.True(!preview.CanRefresh && !preview.Providers[1].CanRefresh);
        var requested = new List<ProviderId?>();
        using var fixture = new NotchViewModel(foundation, refresh: requested.Add);
        fixture.PresentProvider(waiting);
        Assert.True(fixture.CanRefresh && fixture.Providers[1].CanRefresh);
        fixture.RequestRefresh(fixture.Providers[1]);
        fixture.PresentProvider(waiting.BeginRefresh());
        fixture.RequestRefresh(fixture.Providers[1]);
        fixture.PresentProvider(new ProviderState(ProviderId.Codex).SetAvailability(ProviderAvailability.Available));
        fixture.RequestRefresh(null);
        Assert.True(requested.SequenceEqual(new ProviderId?[] { ProviderId.ClaudeCode, null }));
    }

    private static async Task NotchPositionSavesMonitorAndOffsetTogether()
    {
        using var paths = new TemporarySettings();
        var screenA = new DisplayArea("A", "Display 1", new Rectangle(0, 0, 1920, 1080), new Rectangle(0, 0, 1920, 1040), true);
        var screenB = new DisplayArea("B", "Display 2", new Rectangle(1920, 0, 1920, 1080), new Rectangle(1920, 0, 1920, 1040), false);
        using var model = new NotchViewModel(await CreateFoundationAsync(paths));
        model.SetDisplays([screenA, screenB]);
        await model.SaveNotchPositionAsync(0.81, screenA.Id);
        using var restarted = new NotchViewModel(await CreateFoundationAsync(paths));
        restarted.SetDisplays([screenB with { IsPrimary = true }, screenA with { IsPrimary = false }]);
        Assert.Equal(screenA.Id, restarted.EffectiveMonitorId);
        Assert.Equal(0.81, restarted.Settings.NotchHorizontalPosition);
    }

    private static async Task ExitDrainsAcceptedSavesAndFreezesEdits()
    {
        using var paths = new TemporarySettings();
        using var model = new NotchViewModel(await CreateFoundationAsync(paths));
        Task? exit = null;
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(NotchViewModel.Settings))
                exit ??= model.PrepareToExitAsync();
        };
        var save = model.ApplyAsync(model.Settings with { Theme = AppTheme.Dark });
        Assert.True(exit is not null);
        await model.ApplyAsync(model.Settings with { Language = AppLanguage.Turkish });
        await exit!;
        await save;
        var saved = (await paths.Open().LoadAsync()).Settings;
        Assert.Equal(AppTheme.Dark, saved.Theme);
        Assert.Equal(AppLanguage.System, saved.Language);
    }

    private static async Task<FoundationViewModel> CreateFoundationAsync(TemporarySettings paths)
    {
        var foundation = new FoundationViewModel(paths.Open(), CultureInfo.GetCultureInfo("en-US"));
        await foundation.InitializeAsync();
        return foundation;
    }
}
