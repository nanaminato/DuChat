using System.Globalization;

namespace DuChat.Client;

internal static class TextCatalog
{
    public static readonly (string Id, string Name)[] Languages =
    [
        ("zh-CN", "简体中文"), ("zh-TW", "繁體中文"), ("en", "English"),
        ("ja", "日本語"), ("es", "Español")
    ];

    private static readonly JsonObject Default = Load("zh-CN");
    private static JsonObject current = Default;
    public static string Locale { get; private set; } = "zh-CN";
    public static string LanguageName => Languages.First(x => x.Id == Locale).Name;
    // Existing web push subscriptions use the server's two-language wire format.
    public static string PushLanguage => Locale.StartsWith("zh") ? "zh" : "en";
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("zh-CN");

    private static JsonObject Load(string id)
    {
        using var stream = typeof(TextCatalog).Assembly.GetManifestResourceStream($"DuChat.Localization.{id}.json")
            ?? throw new InvalidOperationException($"Missing language resource {id}");
        return JsonNode.Parse(stream)!.AsObject();
    }

    public static string Resolve(string tag)
    {
        var parts = tag.Replace('_', '-').ToLowerInvariant().Split('-');
        return parts[0] switch
        {
            "zh" when parts.Any(x => x is "tw" or "hant" or "hk" or "mo") => "zh-TW",
            "zh" => "zh-CN",
            "ja" => "ja",
            "es" => "es",
            _ => "en"
        };
    }

    public static void SelectLanguage(JsonObject prefs)
    {
        string preference = prefs.Str("locale");
        if (preference.Length == 0)
        {
            preference = prefs.Flag("english") ? "en" : "zh-CN";
            prefs["locale"] = preference;
        }
        var id = Resolve(preference == "system" ? Device.LanguageTag : preference);
        if (id == Locale) return;
        current = id == "zh-CN" ? Default : Load(id);
        Culture = CultureInfo.GetCultureInfo(id);
        Locale = id;
    }

    public static string T(string key) => current.Str(key) is { Length: > 0 } translated ? translated
        : Default.Str(key) is { Length: > 0 } fallback ? fallback : key;

    public static string CommentCount(long count) =>
        count.ToString(Culture) + " " + (count == 1 ? T("CommentOne") : T("Comments"));

    public static string DateLabel(DateTime day) => day.Date == DateTime.Today ? T("Today") :
        day.ToString(Locale switch { "en" => "MMM d, yyyy", "es" => "d MMM yyyy", _ => "yyyy年M月d日" }, Culture);

    public static string ErrorMessage(RequestError error)
    {
        string detail = error.Message;
        if (detail.Length > 0)
        {
            var known = Default.FirstOrDefault(entry => entry.Value?.ToString() == detail).Key;
            if (known != null) return T(known);
            if (Locale == "zh-CN" || current.Any(entry => entry.Value?.ToString() == detail)) return detail;
        }
        return error.Status switch
        {
            400 => T("InvalidEntry"),
            401 => T("InvalidUsernameOrPassword"),
            403 => T("AccessDeniedOrInvalidInvite"),
            404 => T("ContentUnavailable"),
            409 => T("ConflictPleaseRefresh"),
            _ => T("RequestFailed") + error.Status
        };
    }
}
