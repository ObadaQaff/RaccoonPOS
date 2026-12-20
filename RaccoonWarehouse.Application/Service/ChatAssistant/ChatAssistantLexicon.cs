using System.Text.Json;

namespace RaccoonWarehouse.Application.Service.ChatAssistant;

// Words the user typed, reduced to system concepts ("صنف", "ايتم", "item" -> product).
public sealed class ChatAssistantParsedQuestion
{
    public HashSet<string> Concepts { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Intents { get; } = new(StringComparer.Ordinal);
    // Words that are not system vocabulary, e.g. a product or customer name, in the form the user typed them.
    public List<string> Residual { get; } = new();
    public List<(string Typed, string CorrectedTo)> Corrections { get; } = new();

    public bool Has(string concept) => Concepts.Contains(concept);
    public bool HasAny(params string[] concepts) => concepts.Any(Concepts.Contains);
    public bool HasIntent(string intent) => Intents.Contains(intent);
    public bool HasAnyIntent(params string[] intents) => intents.Any(Intents.Contains);
    public string SearchTerm => string.Join(' ', Residual).Trim();
}

public sealed class ChatAssistantLexicon
{
    private const string ConceptTag = "c:";
    private const string IntentTag = "i:";
    private const string FillerTag = "f";

    private readonly Dictionary<string, HashSet<string>> _words = new(StringComparer.Ordinal);
    private readonly List<(string[] Tokens, string Tag)> _phrases = new();
    private readonly List<string> _fuzzyKeys;
    private readonly Dictionary<string, double> _weights = new(StringComparer.Ordinal);

    public ChatAssistantLexicon()
        : this(Path.Combine(AppContext.BaseDirectory, "ChatAssistant", "Knowledge", "ROCCOPOS_LEXICON.json"))
    {
    }

    public ChatAssistantLexicon(string path)
    {
        using (var stream = File.OpenRead(path))
        using (var document = JsonDocument.Parse(stream))
        {
            var root = document.RootElement;
            if (root.TryGetProperty("concepts", out var concepts))
                foreach (var concept in concepts.EnumerateObject())
                    foreach (var term in concept.Value.EnumerateArray())
                        Register(term.GetString(), ConceptTag + concept.Name);
            if (root.TryGetProperty("intents", out var intents))
                foreach (var intent in intents.EnumerateObject())
                    foreach (var term in intent.Value.EnumerateArray())
                        Register(term.GetString(), IntentTag + intent.Name);
            if (root.TryGetProperty("fillers", out var fillers))
                foreach (var term in fillers.EnumerateArray())
                    Register(term.GetString(), FillerTag);
            if (root.TryGetProperty("weights", out var weights))
                foreach (var weight in weights.EnumerateObject())
                    _weights[weight.Name] = weight.Value.GetDouble();
        }

        _phrases.Sort((left, right) => right.Tokens.Length.CompareTo(left.Tokens.Length));
        _fuzzyKeys = _words.Keys
            .Where(key => !key.All(char.IsDigit) && key.Length >= (ChatAssistantTextNormalizer.IsArabic(key) ? 3 : 4))
            .ToList();
    }

    public double WeightOf(string concept) => _weights.TryGetValue(concept, out var weight) ? weight : 1d;

    private void Register(string? term, string tag)
    {
        var normalized = ChatAssistantTextNormalizer.Normalize(term);
        if (normalized.Length == 0) return;
        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(ChatAssistantTextNormalizer.StripDefiniteArticle)
            .ToArray();
        if (tokens.Length == 1)
        {
            if (!_words.TryGetValue(tokens[0], out var tags)) _words[tokens[0]] = tags = new HashSet<string>(StringComparer.Ordinal);
            tags.Add(tag);
        }
        else
        {
            _phrases.Add((tokens, tag));
        }
    }

    public ChatAssistantParsedQuestion Parse(string? text, bool allowFuzzy = true)
    {
        var parsed = new ChatAssistantParsedQuestion();
        var tokens = ChatAssistantTextNormalizer.Tokenize(text);
        if (tokens.Count == 0) return parsed;

        var candidates = tokens.Select(token => ChatAssistantTextNormalizer.Candidates(token.Normalized)).ToList();
        var candidateKeys = candidates
            .Select(list => list.Select(ChatAssistantTextNormalizer.StripDefiniteArticle).ToHashSet(StringComparer.Ordinal))
            .ToList();
        var used = new bool[tokens.Count];
        var tags = new List<string>();

        // Longest phrases first: "نقطة البيع", "سعر الشراء", "كشف حساب".
        foreach (var (phraseTokens, tag) in _phrases)
        {
            for (var start = 0; start + phraseTokens.Length <= tokens.Count; start++)
            {
                var free = true;
                for (var k = 0; k < phraseTokens.Length; k++) free &= !used[start + k];
                if (!free) continue;
                var matches = true;
                for (var k = 0; k < phraseTokens.Length && matches; k++) matches = candidateKeys[start + k].Contains(phraseTokens[k]);
                if (!matches) continue;
                for (var k = 0; k < phraseTokens.Length; k++) used[start + k] = true;
                tags.Add(tag);
            }
        }

        var residual = new List<string>();
        for (var index = 0; index < tokens.Count; index++)
        {
            if (used[index]) continue;
            HashSet<string>? hit = null;
            foreach (var candidate in candidates[index])
            {
                if (_words.TryGetValue(ChatAssistantTextNormalizer.StripDefiniteArticle(candidate), out var found)) { hit = found; break; }
            }

            if (hit == null && allowFuzzy) hit = FindFuzzy(tokens[index].Normalized, parsed);
            if (hit == null)
            {
                if (!residual.Contains(tokens[index].Surface)) residual.Add(tokens[index].Surface);
                continue;
            }
            tags.AddRange(hit);
        }

        foreach (var tag in tags)
        {
            if (tag.StartsWith(ConceptTag, StringComparison.Ordinal)) parsed.Concepts.Add(tag[ConceptTag.Length..]);
            else if (tag.StartsWith(IntentTag, StringComparison.Ordinal)) parsed.Intents.Add(tag[IntentTag.Length..]);
        }
        parsed.Residual.AddRange(residual);
        return parsed;
    }

    // Typo correction. A known word is never "corrected", and a typo that is equally close
    // to words with different meanings stays unknown instead of being guessed.
    private HashSet<string>? FindFuzzy(string token, ChatAssistantParsedQuestion parsed)
    {
        if (token.All(char.IsDigit)) return null;
        var word = ChatAssistantTextNormalizer.StripDefiniteArticle(token);
        if (word.Length < (ChatAssistantTextNormalizer.IsArabic(word) ? 3 : 4)) return null;
        var limit = word.Length <= 6 ? 1 : 2;
        string? best = null;
        var bestDistance = limit + 1;
        var tie = false;
        foreach (var key in _fuzzyKeys)
        {
            if (Math.Abs(key.Length - word.Length) > limit) continue;
            var distance = ChatAssistantTextNormalizer.Distance(word, key, limit);
            if (distance < bestDistance) { bestDistance = distance; best = key; tie = false; }
            else if (distance == bestDistance && best != null && !_words[key].SetEquals(_words[best])) tie = true;
        }

        if (best == null || bestDistance > limit || tie) return null;
        parsed.Corrections.Add((token, best));
        return _words[best];
    }
}
