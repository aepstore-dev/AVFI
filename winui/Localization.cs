using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Flowframes.WinUI;

internal static class L
{
    static readonly Dictionary<string, string> English = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "en.json")))!;
    public static string Language { get; private set; } = "ru";
    public static void Initialize()
    {
        Language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en";
        try { var path = Path.Combine(Locations.Data, "settings.json"); var saved = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))?["language"]?.ToString() : null; if (saved is "ru" or "en") Language = saved; } catch { }
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(Language);
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;
        // Unpackaged Windows apps may not support this system override.
        try { Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = Language; } catch (InvalidOperationException) { }
    }
    public static string T(string value)
    {
        if (Language == "en") return English.GetValueOrDefault(value, value);
        return English.FirstOrDefault(p => p.Value == value).Key ?? value;
    }
    public static string I(FormattableString value) => string.Format(CultureInfo.CurrentCulture, T(value.Format), value.GetArguments());
}
