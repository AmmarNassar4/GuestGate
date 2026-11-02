using System.Text;

namespace GuestGate.Api.Services;

// PDFsharp draws characters one by one, left to right, with no Arabic shaping. This
// turns an Arabic string into the joined presentation forms (U+FExx/U+FBxx) in visual
// order, which any font with those glyphs (Arial, Tahoma, ...) then draws correctly.
// Good for names and short values; not a full Unicode bidi implementation.
internal static class ArabicShaper
{
    // isolated, final, initial, medial (0 = form does not exist: the letter only
    // joins to the letter before it).
    private static readonly Dictionary<char, char[]> Forms = new()
    {
        ['ء'] = new[] { 'ﺀ', '\0', '\0', '\0' },
        ['آ'] = new[] { 'ﺁ', 'ﺂ', '\0', '\0' },
        ['أ'] = new[] { 'ﺃ', 'ﺄ', '\0', '\0' },
        ['ؤ'] = new[] { 'ﺅ', 'ﺆ', '\0', '\0' },
        ['إ'] = new[] { 'ﺇ', 'ﺈ', '\0', '\0' },
        ['ئ'] = new[] { 'ﺉ', 'ﺊ', 'ﺋ', 'ﺌ' },
        ['ا'] = new[] { 'ﺍ', 'ﺎ', '\0', '\0' },
        ['ب'] = new[] { 'ﺏ', 'ﺐ', 'ﺑ', 'ﺒ' },
        ['ة'] = new[] { 'ﺓ', 'ﺔ', '\0', '\0' },
        ['ت'] = new[] { 'ﺕ', 'ﺖ', 'ﺗ', 'ﺘ' },
        ['ث'] = new[] { 'ﺙ', 'ﺚ', 'ﺛ', 'ﺜ' },
        ['ج'] = new[] { 'ﺝ', 'ﺞ', 'ﺟ', 'ﺠ' },
        ['ح'] = new[] { 'ﺡ', 'ﺢ', 'ﺣ', 'ﺤ' },
        ['خ'] = new[] { 'ﺥ', 'ﺦ', 'ﺧ', 'ﺨ' },
        ['د'] = new[] { 'ﺩ', 'ﺪ', '\0', '\0' },
        ['ذ'] = new[] { 'ﺫ', 'ﺬ', '\0', '\0' },
        ['ر'] = new[] { 'ﺭ', 'ﺮ', '\0', '\0' },
        ['ز'] = new[] { 'ﺯ', 'ﺰ', '\0', '\0' },
        ['س'] = new[] { 'ﺱ', 'ﺲ', 'ﺳ', 'ﺴ' },
        ['ش'] = new[] { 'ﺵ', 'ﺶ', 'ﺷ', 'ﺸ' },
        ['ص'] = new[] { 'ﺹ', 'ﺺ', 'ﺻ', 'ﺼ' },
        ['ض'] = new[] { 'ﺽ', 'ﺾ', 'ﺿ', 'ﻀ' },
        ['ط'] = new[] { 'ﻁ', 'ﻂ', 'ﻃ', 'ﻄ' },
        ['ظ'] = new[] { 'ﻅ', 'ﻆ', 'ﻇ', 'ﻈ' },
        ['ع'] = new[] { 'ﻉ', 'ﻊ', 'ﻋ', 'ﻌ' },
        ['غ'] = new[] { 'ﻍ', 'ﻎ', 'ﻏ', 'ﻐ' },
        ['ـ'] = new[] { 'ـ', 'ـ', 'ـ', 'ـ' },
        ['ف'] = new[] { 'ﻑ', 'ﻒ', 'ﻓ', 'ﻔ' },
        ['ق'] = new[] { 'ﻕ', 'ﻖ', 'ﻗ', 'ﻘ' },
        ['ك'] = new[] { 'ﻙ', 'ﻚ', 'ﻛ', 'ﻜ' },
        ['ل'] = new[] { 'ﻝ', 'ﻞ', 'ﻟ', 'ﻠ' },
        ['م'] = new[] { 'ﻡ', 'ﻢ', 'ﻣ', 'ﻤ' },
        ['ن'] = new[] { 'ﻥ', 'ﻦ', 'ﻧ', 'ﻨ' },
        ['ه'] = new[] { 'ﻩ', 'ﻪ', 'ﻫ', 'ﻬ' },
        ['و'] = new[] { 'ﻭ', 'ﻮ', '\0', '\0' },
        ['ى'] = new[] { 'ﻯ', 'ﻰ', '\0', '\0' },
        ['ي'] = new[] { 'ﻱ', 'ﻲ', 'ﻳ', 'ﻴ' },
        ['پ'] = new[] { 'ﭖ', 'ﭗ', 'ﭘ', 'ﭙ' },
        ['چ'] = new[] { 'ﭺ', 'ﭻ', 'ﭼ', 'ﭽ' },
        ['ژ'] = new[] { 'ﮊ', 'ﮋ', '\0', '\0' },
        ['ک'] = new[] { 'ﮎ', 'ﮏ', 'ﮐ', 'ﮑ' },
        ['گ'] = new[] { 'ﮒ', 'ﮓ', 'ﮔ', 'ﮕ' },
        ['ی'] = new[] { 'ﯼ', 'ﯽ', 'ﯾ', 'ﯿ' }
    };

    // Lam + alef variants: isolated, final.
    private static readonly Dictionary<char, (char Isolated, char Final)> LamAlef = new()
    {
        ['آ'] = ('ﻵ', 'ﻶ'),
        ['أ'] = ('ﻷ', 'ﻸ'),
        ['إ'] = ('ﻹ', 'ﻺ'),
        ['ا'] = ('ﻻ', 'ﻼ')
    };

    public static bool ContainsArabic(string text) => text.Any(IsArabic);

    public static string Shape(string text)
    {
        if (!ContainsArabic(text)) return text;

        // Harakat are dropped: once the string is reversed they would land before
        // their letter, and names rarely carry them.
        var chars = text.Where(c => c is < 'ً' or > 'ْ').ToArray();
        var shaped = new StringBuilder(chars.Length);

        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (!Forms.TryGetValue(c, out var forms)) { shaped.Append(c); continue; }

            // Hamza (no final form) never connects to the letter before it.
            var joinsBefore = forms[1] != '\0' && i > 0 && JoinsForward(chars[i - 1]);

            if (c == 'ل' && i + 1 < chars.Length && LamAlef.TryGetValue(chars[i + 1], out var ligature))
            {
                shaped.Append(joinsBefore ? ligature.Final : ligature.Isolated);
                i++;
                continue;
            }

            var joinsAfter = forms[2] != '\0' && i + 1 < chars.Length &&
                             Forms.TryGetValue(chars[i + 1], out var next) && next[1] != '\0';
            shaped.Append((joinsBefore, joinsAfter) switch
            {
                (true, true) => forms[3],
                (true, false) => forms[1],
                (false, true) => forms[2],
                _ => forms[0]
            });
        }

        return ToVisualOrder(shaped.ToString());
    }

    // A letter connects to the next one only if it has initial/medial forms.
    private static bool JoinsForward(char c) => Forms.TryGetValue(c, out var f) && f[2] != '\0';

    // Right-to-left paragraph: reverse the runs, but keep Latin words and numbers
    // (e.g. "Room 12") reading left to right inside.
    private static string ToVisualOrder(string logical)
    {
        var runs = new List<string>();
        var i = 0;
        while (i < logical.Length)
        {
            var ltr = IsLtr(logical[i]);
            var start = i;
            while (i < logical.Length && IsLtr(logical[i]) == ltr) i++;
            var run = logical[start..i];
            runs.Add(ltr ? run : new string(run.Reverse().ToArray()));
        }
        runs.Reverse();
        return string.Concat(runs);
    }

    private static bool IsLtr(char c) => char.IsAsciiLetterOrDigit(c) || c is '.' or ':' or '/' or '-' or '+';

    private static bool IsArabic(char c) => c is >= '؀' and <= 'ۿ';
}
