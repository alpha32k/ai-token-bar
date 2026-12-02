using System.Globalization;
using System.Resources;
using System.Windows.Markup;
using AITokenBar.Core.Settings;

namespace AITokenBar.App.Localization;

public sealed class AppStrings
{
    private static readonly ResourceManager Resources = new("AITokenBar.App.Localization.Strings", typeof(AppStrings).Assembly);

    public AppStrings(AppLanguage language, CultureInfo systemCulture)
    {
        ArgumentNullException.ThrowIfNull(systemCulture);
        var cultureName = language switch
        {
            AppLanguage.English => "en",
            AppLanguage.Turkish => "tr",
            AppLanguage.System => systemCulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en",
            _ => throw new ArgumentOutOfRangeException(nameof(language))
        };
        Culture = CultureInfo.GetCultureInfo(cultureName);
        Language = XmlLanguage.GetLanguage(Culture.IetfLanguageTag);
    }

    public CultureInfo Culture { get; }
    public XmlLanguage Language { get; }
    public string Title => Get(nameof(Title));
    public string NotConnected => Get(nameof(NotConnected));
    public string this[string key] => Get(key);

    private string Get(string key) => Resources.GetString(key, Culture)
        ?? throw new MissingManifestResourceException($"Missing resource '{key}'.");
}
