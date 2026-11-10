using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GuestGate.Api.Services;

public sealed record FormOption(string Value, string Text);

// Ready-to-render description of one guest field. The pages draw exactly this and
// never inspect the raw template: input kind, labels, read-only state, options and
// the current value are all decided here.
public sealed record FormFieldView(
    string Key,
    string Label,
    string Input,
    bool Required,
    bool ReadOnly,
    bool Wide,
    string? Value,
    string? Placeholder,
    string? Hint,
    IReadOnlyList<FormOption>? Options,
    PhoneParseResult? Phone);

public sealed record FormValidationResult(Dictionary<string, object?> Data, Dictionary<string, string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

internal static class GuestFormSchema
{
    private static readonly FormOption[] LanguageOptions =
    {
        new("en", "English"), new("ar", "العربية"), new("fr", "Français"), new("es", "Español"),
        new("de", "Deutsch"), new("zh", "中文"), new("ja", "日本語"), new("ru", "Русский"),
        new("pt", "Português"), new("it", "Italiano"), new("ko", "한국어"), new("hi", "हिन्दी"),
        new("tr", "Türkçe"), new("fa", "فارسی"), new("nl", "Nederlands")
    };

    private static readonly string[] PhoneDataTypes = { "phone", "tel", "telephone", "mobile", "cell", "cellphone" };
    private static readonly string[] PhoneKeywords =
    {
        "mobile", "phone", "telephone", "cellphone", "whatsapp",
        "موبايل", "جوال", "هاتف", "تليفون", "تلفون", "محمول"
    };
    // Short keywords only count as whole words, so "Hotel" is not a phone field.
    private static readonly Regex ShortPhoneWord = new(@"(^|[^a-z])(tel|cell)([^a-z]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex EmailPattern = new(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.CultureInvariant);
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    private sealed record FieldDef(
        string Key,
        string Label,
        string DataType,
        int Order,
        bool Required,
        bool Editable,
        int? MinLength,
        int? MaxLength,
        string? Pattern,
        string? Placeholder,
        JsonElement? DefaultValue,
        IReadOnlyList<FormOption> EnumOptions)
    {
        public bool IsLanguage =>
            new[] { "language", "lang", "اللغة" }.Any(s => (Key + " " + Label).Contains(s, StringComparison.OrdinalIgnoreCase)) ||
            DataType is "language" or "lang" or "languagecode";

        public bool IsPhone =>
            PhoneDataTypes.Contains(DataType) ||
            PhoneKeywords.Any(k => (Key + " " + Label).Contains(k, StringComparison.OrdinalIgnoreCase)) ||
            ShortPhoneWord.IsMatch(Key + " " + Label);

        // A searchable country picker (same list as the phone field) that stores
        // the ISO 3166 alpha-2 code, e.g. "SA".
        public bool IsCountry => DataType is "country" or "countrycode" or "iso2";

        public string Input =>
            IsCountry ? "country" :
            IsLanguage ? "select" :
            IsPhone ? "phone" :
            DataType switch
            {
                "enum" => "select",
                "textarea" or "multiline" or "notes" => "textarea",
                "number" => "number",
                "date" => "date",
                "email" => "email",
                _ => "text"
            };

        public IReadOnlyList<FormOption> Options =>
            IsLanguage ? new[] { new FormOption(string.Empty, "Select…") }.Concat(LanguageOptions).ToArray() : EnumOptions;
    }

    public static IReadOnlyList<FormFieldView> BuildFields(string templateJson, string prefillJson)
    {
        var prefill = ParseObject(prefillJson);
        return ReadFields(templateJson).Select(f => ToView(f, prefill)).ToList();
    }

    public static FormValidationResult Validate(string templateJson, string prefillJson, JsonElement submitted)
    {
        var prefill = ParseObject(prefillJson);
        var data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var errors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var field in ReadFields(templateJson))
        {
            // Read-only fields always keep the reception's value; whatever the browser
            // sent for them is ignored.
            if (!field.Editable)
            {
                var kept = ScalarText(InitialValue(field, prefill)) ?? string.Empty;
                if (field.Input == "phone" && PhoneNumbers.Parse(kept, null).E164 is { Length: > 0 } e164) kept = e164;
                data[field.Key] = field.Input == "date" && kept.Length == 0 ? null : kept;
                continue;
            }

            var raw = submitted.ValueKind == JsonValueKind.Object && TryGetProperty(submitted, field.Key, out var v) ? v : (JsonElement?)null;

            if (field.Input == "phone")
            {
                var (value, error) = ValidatePhone(field, raw);
                data[field.Key] = value;
                if (error is not null) errors[field.Key] = error;
                continue;
            }

            var text = (ScalarText(raw) ?? string.Empty).Trim();
            if (field.Input == "country") text = text.ToUpperInvariant();
            if (field.Input == "date" && text.Length == 0)
            {
                data[field.Key] = null;
            }
            else
            {
                data[field.Key] = text;
            }

            var message = ValidateText(field, text);
            if (message is not null) errors[field.Key] = message;
        }

        return new FormValidationResult(data, errors);
    }

    private static string? ValidateText(FieldDef field, string text)
    {
        if (text.Length == 0) return field.Required ? "This field is required." : null;

        if (field.MinLength is { } min && text.Length < min) return $"Must be at least {min} characters.";
        if (field.MaxLength is { } max && text.Length > max) return $"Must be at most {max} characters.";

        switch (field.Input)
        {
            case "number" when !decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out _):
                return "Please enter a number.";
            case "date" when !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _):
                return "Please enter a valid date.";
            case "email" when !EmailPattern.IsMatch(text):
                return "Please enter a valid email address.";
            case "select" when field.Options.All(o => !string.Equals(o.Value, text, StringComparison.Ordinal)):
                return "Please choose one of the listed options.";
            case "country" when PhoneNumbers.FindCountry(text) is null:
                return "Please choose a country from the list.";
        }

        // Textareas never enforced the template regex (browsers ignore `pattern` there).
        if (field.Input != "textarea" && !MatchesPattern(field.Pattern, text)) return "Please match the requested format.";
        return null;
    }

    private static (string Value, string? Error) ValidatePhone(FieldDef field, JsonElement? raw)
    {
        string? number;
        string? country = null;
        if (raw is { ValueKind: JsonValueKind.Object } obj)
        {
            number = TryGetProperty(obj, "number", out var n) ? ScalarText(n) : null;
            country = TryGetProperty(obj, "country", out var c) ? ScalarText(c) : null;
        }
        else
        {
            number = ScalarText(raw);
        }

        var parsed = PhoneNumbers.Parse(number, country);
        if (parsed.E164.Length == 0)
        {
            if (parsed.Status == "unknown_country") return (string.Empty, "Unknown country code.");
            return (string.Empty, field.Required ? "Please enter a mobile number." : null);
        }

        if (!parsed.Valid) return (parsed.E164, "Please enter a valid mobile number for the selected country.");
        // The template regex describes the national digits (e.g. ^[0-9]{9,15}$).
        if (!MatchesPattern(field.Pattern, parsed.National)) return (parsed.E164, "Please match the requested format.");
        return (parsed.E164, null);
    }

    private static bool MatchesPattern(string? pattern, string value)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return true;
        try
        {
            // Same semantics as the HTML `pattern` attribute: the whole value must match.
            return Regex.IsMatch(value, $"^(?:{pattern})$", RegexOptions.CultureInvariant, RegexTimeout);
        }
        catch (ArgumentException)
        {
            return true; // A pattern .NET cannot parse is a template bug, not a guest error.
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static FormFieldView ToView(FieldDef field, JsonElement prefill)
    {
        var initial = InitialValue(field, prefill);
        var input = field.Input;

        PhoneParseResult? phone = null;
        string? value;
        if (input == "phone")
        {
            phone = PhoneNumbers.Parse(ScalarText(initial), null);
            value = phone.E164;
        }
        else if (input == "country")
        {
            // only a code the list knows is shown as picked
            var code = (ScalarText(initial) ?? string.Empty).Trim().ToUpperInvariant();
            value = PhoneNumbers.FindCountry(code) is null ? string.Empty : code;
        }
        else
        {
            value = ScalarText(initial) ?? string.Empty;
        }

        return new FormFieldView(
            Key: field.Key,
            Label: field.Label + (field.Required ? " *" : string.Empty),
            Input: input,
            Required: field.Required,
            ReadOnly: !field.Editable,
            Wide: input == "textarea",
            Value: value,
            Placeholder: input == "phone" ? field.Placeholder ?? "Mobile number" : field.Placeholder,
            Hint: input == "phone" ? "Select the country and enter the number; it will be saved in international format like +9665xxxxxxx." : null,
            Options: input == "select" ? field.Options : null,
            Phone: phone);
    }

    private static JsonElement? InitialValue(FieldDef field, JsonElement prefill)
    {
        if (prefill.ValueKind == JsonValueKind.Object && TryGetProperty(prefill, field.Key, out var p) && p.ValueKind != JsonValueKind.Null)
        {
            return p;
        }
        return field.DefaultValue;
    }

    private static List<FieldDef> ReadFields(string templateJson)
    {
        var fields = new List<FieldDef>();
        JsonElement root;
        try { root = JsonDocument.Parse(string.IsNullOrWhiteSpace(templateJson) ? "{}" : templateJson).RootElement; }
        catch (JsonException) { return fields; }

        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("fields", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return fields;
        }

        foreach (var f in list.EnumerateArray())
        {
            if (f.ValueKind != JsonValueKind.Object) continue;
            if (!GuestFormBuilder.IsStartFormField(f) || !GuestFormBuilder.IsGuestVisibleField(f)) continue;
            var key = GuestFormBuilder.GetFieldKey(f);
            if (string.IsNullOrWhiteSpace(key)) continue;

            var guest = f.TryGetProperty("guest", out var g) && g.ValueKind == JsonValueKind.Object ? g : default;
            var validation = f.TryGetProperty("validation", out var val) && val.ValueKind == JsonValueKind.Object ? val : default;

            fields.Add(new FieldDef(
                Key: key,
                Label: FirstString(f, "label", "title") ?? key,
                DataType: (FirstString(f, "dataType") ?? "text").Trim().ToLowerInvariant(),
                Order: f.TryGetProperty("order", out var o) && o.TryGetInt32(out var order) ? order : 0,
                Required: Flag(guest, "required", false),
                Editable: Flag(guest, "editable", true),
                MinLength: PositiveInt(validation, "minLength"),
                MaxLength: PositiveInt(validation, "maxLength"),
                Pattern: FirstString(validation, "regex"),
                Placeholder: FirstString(f, "placeholder"),
                DefaultValue: f.TryGetProperty("defaultValue", out var d) && d.ValueKind != JsonValueKind.Null ? d.Clone() : null,
                EnumOptions: ReadOptions(f)));
        }

        return fields.OrderBy(x => x.Order).ToList();
    }

    private static IReadOnlyList<FormOption> ReadOptions(JsonElement field)
    {
        if (!field.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array) return Array.Empty<FormOption>();

        var result = new List<FormOption>();
        foreach (var o in options.EnumerateArray())
        {
            if (o.ValueKind == JsonValueKind.Object)
            {
                var value = FirstScalar(o, "value", "key", "id", "text") ?? string.Empty;
                result.Add(new FormOption(value, FirstScalar(o, "label", "text") ?? value));
            }
            else
            {
                var text = ScalarText(o) ?? string.Empty;
                result.Add(new FormOption(text, text));
            }
        }
        return result;
    }

    private static JsonElement ParseObject(string json)
    {
        try
        {
            var root = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json).RootElement;
            return root.ValueKind == JsonValueKind.Object ? root : JsonDocument.Parse("{}").RootElement;
        }
        catch (JsonException)
        {
            return JsonDocument.Parse("{}").RootElement;
        }
    }

    private static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value)) return true;
        foreach (var p in obj.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) { value = p.Value; return true; }
        }
        value = default;
        return false;
    }

    private static string? ScalarText(JsonElement? value)
    {
        return value?.ValueKind switch
        {
            JsonValueKind.String => value.Value.GetString(),
            JsonValueKind.Number => value.Value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }

    private static string? FirstString(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in names)
        {
            if (obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())) return v.GetString();
        }
        return null;
    }

    private static string? FirstScalar(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (obj.TryGetProperty(name, out var v) && ScalarText(v) is { } text) return text;
        }
        return null;
    }

    private static bool Flag(JsonElement obj, string name, bool fallback)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var v)) return fallback;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(v.GetString(), out var b) => b,
            _ => fallback
        };
    }

    private static int? PositiveInt(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var v)) return null;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n > 0 ? n : null;
    }
}
