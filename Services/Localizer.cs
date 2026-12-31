using System.Globalization;
using Microsoft.Windows.ApplicationModel.Resources;
using Microsoft.Windows.Globalization;

namespace MonitorWizard.Services;

/// <summary>
/// Texts come from Strings/{language}/Resources.resw. XAML reads them with x:Uid, code with
/// <see cref="Get"/>. The build fails if a text is missing in one of the languages.
/// </summary>
public static class Localizer
{
    public const string English = "en-US";
    public const string Spanish = "es";

    // Read before any override. Anything that is not Spanish falls back to English.
    private static readonly string WindowsLanguage =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? Spanish : English;

    private static volatile ResourceLoader? _resources;

    /// <summary>Raised after the language changes, so open windows can reload their texts.</summary>
    public static event Action? LanguageChanged;

    /// <param name="language">A supported language, or empty to follow Windows.</param>
    public static void SetLanguage(string language)
    {
        ApplicationLanguages.PrimaryLanguageOverride =
            language is English or Spanish ? language : WindowsLanguage;
        _resources = new ResourceLoader();
        LanguageChanged?.Invoke();
    }

    public static string Get(string key)
    {
        var text = (_resources ??= new ResourceLoader()).GetString(key);
        return string.IsNullOrEmpty(text) ? key : text;
    }

    public static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), values);
}
