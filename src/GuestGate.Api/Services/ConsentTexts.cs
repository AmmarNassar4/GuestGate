using GuestGate.Api.Models;

namespace GuestGate.Api.Services;

// Every word the consent screen shows, in both languages, so the kiosk only has to
// pick views[language] and put the strings on screen.
internal static class ConsentTexts
{
    private static readonly Dictionary<string, (string En, string Ar)> Strings = new()
    {
        ["title"] = ("Terms and Conditions", "الشروط والأحكام"),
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

    public static string Get(string? language, string key)
    {
        var (en, ar) = Strings[key];
        return ConsentTermsLoader.NormalizeLanguage(language) == "ar" ? ar : en;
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
            title = Get(language, "title"),
            languageLabel = Get(language, "language"),
            guestLine = GuestLine(request, ar),
            terms,
            acceptText = Get(language, "accept"),
            signatureTitle = Get(language, "signature"),
            clearText = Get(language, "clear"),
            submitText = Get(language, "submit"),
            savingText = Get(language, "saving"),
            savedText = Get(language, "saved")
        };
    }

    private static string GuestLine(ConsentRequest request, bool ar)
    {
        var name = request.GuestName.Trim();
        var id = request.IdentityNumber.Trim();
        var parts = new List<string>();
        if (name.Length > 0) parts.Add((ar ? "الضيف: " : "Guest: ") + name);
        if (id.Length > 0) parts.Add((ar ? "الهوية: " : "ID: ") + id);
        return string.Join(" - ", parts);
    }

    private static string FirstNonEmpty(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) ? first : second ?? string.Empty;
}
