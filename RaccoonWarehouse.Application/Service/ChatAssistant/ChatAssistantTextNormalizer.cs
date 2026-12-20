using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RaccoonWarehouse.Application.Service.ChatAssistant;

// Turns free text (Arabic, dialect, English, Arabizi) into comparable tokens.
public static class ChatAssistantTextNormalizer
{
    private static readonly string[] DefiniteArticlePrefixes = { "وال", "بال", "فال", "كال", "عال", "لل", "ال" };
    private static readonly string[] ConjunctionPrefixes = { "و", "ف", "ب", "ل", "ك" };
    private static readonly string[] VerbPrefixes = { "بن", "بت", "بي", "با", "ن", "ت", "ي", "ا", "ب" };
    private static readonly string[] ArabicSuffixes = { "هما", "كما", "ها", "هم", "هن", "كم", "نا", "ات", "ين", "ون", "ان", "يه", "ه", "ي", "ك" };
    private static readonly (string Suffix, string Replacement)[] EnglishSuffixes =
    {
        ("ies", "y"), ("es", ""), ("s", ""), ("ing", ""), ("ing", "e"), ("ed", ""), ("ed", "e"), ("d", "")
    };
    private static readonly char[] Separators = { ' ', '\t', '\r', '\n', '?', '؟', '!', '.', ',', '،', ':', ';', '-', '(', ')', '/', '\\', '"', '\'' };
    private static readonly Regex RepeatedLetters = new(@"(.)\1{2,}", RegexOptions.Compiled);

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            if (character == 'ـ') continue;
            var normalized = character switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                'ؤ' => 'و',
                'ئ' => 'ي',
                'گ' => 'ك',
                'ڤ' => 'ف',
                'پ' => 'ب',
                'چ' => 'ج',
                >= '٠' and <= '٩' => (char)('0' + (character - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (character - '۰')),
                _ => char.ToLowerInvariant(character)
            };
            if (normalized == 'ء') continue;
            builder.Append(char.IsLetterOrDigit(normalized) ? normalized : ' ');
        }

        var collapsed = RepeatedLetters.Replace(builder.ToString(), "$1");
        return string.Join(' ', collapsed.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    // Each token keeps the word the user typed, for search terms such as product names.
    public static IReadOnlyList<(string Normalized, string Surface)> Tokenize(string? text)
    {
        var tokens = new List<(string, string)>();
        if (string.IsNullOrWhiteSpace(text)) return tokens;
        foreach (var raw in text.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var part in Normalize(raw).Split(' ', StringSplitOptions.RemoveEmptyEntries))
                tokens.Add((part, raw));
        }
        return tokens;
    }

    public static bool IsArabic(string word) => word.Any(character => character is >= '\u0600' and <= '\u06ff');

    public static string StripDefiniteArticle(string word)
    {
        foreach (var prefix in DefiniteArticlePrefixes)
        {
            if (word.StartsWith(prefix, StringComparison.Ordinal) && word.Length - prefix.Length >= 2)
                return word[prefix.Length..];
        }
        return word;
    }

    // Possible base forms of one token, most literal first: بالفاتورة -> فاتوره, بضيفها -> ضيف.
    public static IReadOnlyList<string> Candidates(string word)
    {
        var result = new List<string> { word };
        void Add(string candidate)
        {
            if (!string.IsNullOrEmpty(candidate) && !result.Contains(candidate)) result.Add(candidate);
        }

        if (IsArabic(word))
        {
            Add(StripDefiniteArticle(word));
            var bases = new List<string>(result);
            foreach (var prefix in ConjunctionPrefixes)
            {
                if (!word.StartsWith(prefix, StringComparison.Ordinal) || word.Length - prefix.Length < 3) continue;
                var rest = word[prefix.Length..];
                Add(rest);
                Add(StripDefiniteArticle(rest));
                bases.Add(rest);
                bases.Add(StripDefiniteArticle(rest));
            }

            foreach (var root in bases.Distinct().ToList())
            {
                foreach (var suffix in ArabicSuffixes)
                {
                    if (!root.EndsWith(suffix, StringComparison.Ordinal) || root.Length - suffix.Length < 2) continue;
                    var stem = root[..^suffix.Length];
                    Add(stem);
                    if (stem.EndsWith('ت')) Add(stem[..^1] + "ه");
                }
                foreach (var prefix in VerbPrefixes)
                {
                    if (root.StartsWith(prefix, StringComparison.Ordinal) && root.Length - prefix.Length >= 3)
                        Add(root[prefix.Length..]);
                }
            }
        }
        else
        {
            foreach (var (suffix, replacement) in EnglishSuffixes)
            {
                if (word.EndsWith(suffix, StringComparison.Ordinal) && word.Length - suffix.Length >= 3)
                    Add(word[..^suffix.Length] + replacement);
            }
        }

        return result;
    }

    // Damerau-Levenshtein distance; returns limit + 1 as soon as the distance exceeds the limit.
    public static int Distance(string left, string right, int limit)
    {
        if (Math.Abs(left.Length - right.Length) > limit) return limit + 1;
        var d = new int[left.Length + 1, right.Length + 1];
        for (var i = 0; i <= left.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= right.Length; j++) d[0, j] = j;
        for (var i = 1; i <= left.Length; i++)
        {
            var rowMinimum = int.MaxValue;
            for (var j = 1; j <= right.Length; j++)
            {
                var cost = left[i - 1] == right[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && left[i - 1] == right[j - 2] && left[i - 2] == right[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                rowMinimum = Math.Min(rowMinimum, d[i, j]);
            }
            if (rowMinimum > limit) return limit + 1;
        }
        return d[left.Length, right.Length];
    }
}
