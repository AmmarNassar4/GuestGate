using System.Text.Json;
using GuestGate.Api.Models;

namespace GuestGate.Api.Services;

// Every word the signature page shows, in both languages, so the kiosk only has to
// pick views[language] and put the strings on screen. The sender may replace any of them
// per request (title included), so a new document to sign needs no change here.
internal static class ConsentTexts
{
    private static readonly Dictionary<string, (string En, string Ar)> Strings = new()
    {
        ["title"] = ("Terms and Conditions", "الشروط والأحكام"),
        ["guest"] = ("Guest", "الضيف"),
        ["id"] = ("ID", "الهوية"),
        ["language"] = ("Language", "اللغة"),
        ["accept"] = ("I have read and agree to the terms and conditions.", "قرأت وأوافق على الشروط والأحكام."),
        ["signature"] = ("Signature", "التوقيع"),
        ["clear"] = ("Clear signature", "مسح التوقيع"),
        ["submit"] = ("Submit signed consent", "إرسال الموافقة الموقعة"),
        ["saving"] = ("Saving...", "جارٍ الحفظ..."),
        ["saved"] = ("Saved.", "تم الحفظ."),
        ["mustAccept"] = ("Please accept the terms first.", "يجب الموافقة على الشروط أولاً."),
        ["mustSign"] = ("Please sign first.", "يرجى التوقيع أولاً."),
        ["expired"] = ("Consent request expired", "انتهت صلاحية طلب الموافقة."),
        ["inactive"] = ("Consent request is no longer active", "طلب الموافقة لم يعد نشطاً."),
        ["alreadySigned"] = ("Consent request is already signed", "تم توقيع طلب الموافقة مسبقاً."),
        ["notFound"] = ("Consent request not found", "طلب الموافقة غير موجود.")
    };

    private const int MaxLength = 500;

    // The replaced words as they are stored; null = none. Unknown words and languages are dropped.
    public static string? ToJson(Dictionary<string, Dictionary<string, string?>?>? texts)
    {
        var kept = new Dictionary<string, Dictionary<string, string>>();
        foreach (var language in new[] { "en", "ar" })
        {
            var words = texts?.FirstOrDefault(x => string.Equals(x.Key, language, StringComparison.OrdinalIgnoreCase)).Value;
            if (words is null) continue;
            var own = new Dictionary<string, string>();
            foreach (var (key, value) in words)
            {
                var text = value?.Trim() ?? string.Empty;
                if (text.Length == 0 || !Strings.ContainsKey(key)) continue;
                own[key] = text.Length > MaxLength ? text[..MaxLength] : text;
            }
            if (own.Count > 0) kept[language] = own;
        }
        return kept.Count == 0 ? null : JsonSerializer.Serialize(kept);
    }

    public static string? NormalizeKind(string? kind)
    {
        var name = kind?.Trim().ToLowerInvariant() ?? string.Empty;
        return name.Length == 0 ? null : name.Length > 20 ? name[..20] : name;
    }

    // One word of the page: the request's own, else the built-in one.
    public static string Get(string? language, string key, ConsentRequest? request = null)
    {
        var ar = ConsentTermsLoader.NormalizeLanguage(language) == "ar";
        if (Own(request).GetValueOrDefault(ar ? "ar" : "en")?.GetValueOrDefault(key) is { Length: > 0 } own) return own;
        var text = Strings[key];
        return ar ? text.Ar : text.En;
    }

    private static Dictionary<string, Dictionary<string, string>> Own(ConsentRequest? request)
    {
        if (string.IsNullOrWhiteSpace(request?.TextsJson)) return [];
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(request.TextsJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static object BuildViews(ConsentRequest request) => new
    {
        en = BuildView(request, "en"),
        ar = BuildView(request, "ar")
    };

    private static object BuildView(ConsentRequest request, string language)
    {
        var ar = language == "ar";
        var terms = ar
            ? FirstNonEmpty(request.TermsAr, request.TermsEn)
            : FirstNonEmpty(request.TermsEn, request.TermsAr);

        return new
        {
            language,
            dir = ar ? "rtl" : "ltr",
            title = Get(language, "title", request),
            languageLabel = Get(language, "language", request),
            guestLine = GuestLine(request, language),
            terms,
            acceptText = Get(language, "accept", request),
            signatureTitle = Get(language, "signature", request),
            clearText = Get(language, "clear", request),
            submitText = Get(language, "submit", request),
            savingText = Get(language, "saving", request),
            savedText = Get(language, "saved", request)
        };
    }

    private static string GuestLine(ConsentRequest request, string language)
    {
        var name = request.GuestName.Trim();
        var id = request.IdentityNumber.Trim();
        var parts = new List<string>();
        if (name.Length > 0) parts.Add(Get(language, "guest", request) + ": " + name);
        if (id.Length > 0) parts.Add(Get(language, "id", request) + ": " + id);
        return string.Join(" - ", parts);
    }

    private static string FirstNonEmpty(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) ? first : second ?? string.Empty;
}
