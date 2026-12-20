using RaccoonWarehouse.Core.ChatAssistant;
using RaccoonWarehouse.Domain.ChatAssistant.DTOs;
using System.Text.Json;

namespace RaccoonWarehouse.Application.Service.ChatAssistant;

public sealed class ChatAssistantKnowledgeService : IChatAssistantKnowledgeService
{
    private const string LiteralPrefix = "lit:";
    private const double MissingPenalty = 0.5;
    private const double ExtraPenalty = 0.35;
    private const double BroadBonus = 0.25;
    private const double SizePenalty = 0.04;
    private const double MinimumScore = 2.0;
    private const double AmbiguityMargin = 0.8;
    private const double SingleConceptMargin = 2.0;
    private const double SuggestionMinimum = 0.5;

    private static readonly string[] ExplainIntents = { "explain", "what", "why" };
    private static readonly string[] FollowUpIntents = { "why", "how", "what", "explain", "where" };
    private static readonly HashSet<string> ActionConcepts = new(StringComparer.Ordinal)
    {
        "create", "edit", "adjust", "correct", "delete", "enter", "out", "pay", "receive", "return", "hold", "resume", "transfer", "post", "import", "export"
    };
    private static readonly HashSet<string> ReportLikeConcepts = new(StringComparer.Ordinal)
    {
        "report", "summary", "show", "list", "howmuch", "valuation", "profit", "pnl", "cashflow", "movement", "inactive", "minimum"
    };

    private readonly ChatAssistantLexicon _lexicon;
    private readonly Lazy<Task<KnowledgeIndex>> _index;

    public ChatAssistantKnowledgeService() : this(new ChatAssistantLexicon())
    {
    }

    public ChatAssistantKnowledgeService(ChatAssistantLexicon lexicon)
    {
        _lexicon = lexicon;
        _index = new Lazy<Task<KnowledgeIndex>>(BuildIndexAsync);
    }

    public async Task<ChatAssistantHelpTopicDto?> FindTopicAsync(string question, CancellationToken cancellationToken = default)
    {
        var match = await FindMatchesAsync(question, null, cancellationToken);
        if (match.Best == null) return null;
        match.Best.IsAmbiguous = match.IsAmbiguous;
        return match.Best;
    }

    public async Task<ChatAssistantHelpTopicDto?> GetTopicAsync(string topicId, CancellationToken cancellationToken = default)
    {
        var index = await _index.Value.WaitAsync(cancellationToken);
        return index.Topics.FirstOrDefault(topic => string.Equals(topic.Topic.Id, topicId, StringComparison.OrdinalIgnoreCase))?.Topic;
    }

    public async Task<IReadOnlyList<ChatAssistantHelpTopicDto>> GetTopicsAsync(CancellationToken cancellationToken = default)
    {
        var index = await _index.Value.WaitAsync(cancellationToken);
        return index.Topics.Select(topic => topic.Topic).ToList();
    }

    public async Task<ChatAssistantMatchResultDto> FindMatchesAsync(string question, string? previousTopicId = null, CancellationToken cancellationToken = default)
    {
        var index = await _index.Value.WaitAsync(cancellationToken);
        var parsed = _lexicon.Parse(question);
        var intents = parsed.Intents.ToArray();
        var query = new HashSet<string>(parsed.Concepts, StringComparer.Ordinal);
        foreach (var word in parsed.Residual)
        {
            var literal = LiteralPrefix + ChatAssistantTextNormalizer.Normalize(word);
            if (index.DocumentFrequency.ContainsKey(literal)) query.Add(literal);
        }

        // "طيب ليش؟" / "and how?" with no subject of its own refers to the previous answer.
        if (query.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(previousTopicId) && parsed.HasAnyIntent(FollowUpIntents))
            {
                var previous = await GetTopicAsync(previousTopicId, cancellationToken);
                if (previous != null) return new ChatAssistantMatchResultDto { Best = previous, Intents = intents, IsFollowUp = true };
            }
            return new ChatAssistantMatchResultDto { Intents = intents };
        }

        var ranked = index.Topics
            .Select(topic => (Topic: topic, Score: Score(index, query, topic)))
            .Where(result => result.Score.HasValue)
            .Select(result => (result.Topic, Score: result.Score!.Value))
            .OrderByDescending(result => result.Score)
            .ToList();

        if (ranked.Count == 0) return new ChatAssistantMatchResultDto { Intents = intents };
        if (ranked[0].Score < MinimumScore)
        {
            // Not sure enough to answer: offer the closest topics as "did you mean".
            return new ChatAssistantMatchResultDto
            {
                Intents = intents,
                Alternatives = ranked.Where(result => result.Score >= SuggestionMinimum).Take(3).Select(result => result.Topic.Topic).ToList()
            };
        }

        var explains = parsed.HasAnyIntent(ExplainIntents);
        // Overview topics are a fallback: a specific topic that is nearly as good wins, unless the user asks "what is ...".
        if (IsOverview(ranked[0].Topic) && !explains)
        {
            var specificIndex = ranked.FindIndex(1, result => !IsOverview(result.Topic) && result.Score >= ranked[0].Score - AmbiguityMargin);
            if (specificIndex > 0)
            {
                var specific = ranked[specificIndex];
                ranked.RemoveAt(specificIndex);
                ranked.Insert(0, specific);
            }
        }

        var contentConcepts = query.Count(concept => !concept.StartsWith(LiteralPrefix, StringComparison.Ordinal));
        var margin = contentConcepts == 1 && !explains ? SingleConceptMargin : AmbiguityMargin;
        var alternatives = ranked.Skip(1).Take(2)
            .Where(result => result.Score >= ranked[0].Score - margin && !IsOverview(result.Topic))
            .Select(result => result.Topic.Topic)
            .ToList();

        return new ChatAssistantMatchResultDto { Best = ranked[0].Topic.Topic, Alternatives = alternatives, Intents = intents };
    }

    private double? Score(KnowledgeIndex index, HashSet<string> query, IndexedTopic topic)
    {
        double? best = null;
        foreach (var keyword in topic.Keywords)
        {
            var hits = keyword.Where(query.Contains).ToList();
            if (hits.Count == 0) continue;
            var score = hits.Sum(concept => Weight(index, concept))
                        - MissingPenalty * keyword.Where(concept => !query.Contains(concept)).Sum(concept => Weight(index, concept));
            if (best == null || score > best) best = score;
        }
        if (best == null) return null;

        var broad = query.Where(topic.Union.Contains).Sum(concept => Weight(index, concept));
        var extra = query
            .Where(concept => !topic.Union.Contains(concept) && !concept.StartsWith(LiteralPrefix, StringComparison.Ordinal))
            .Sum(concept => Weight(index, concept));
        var result = best.Value + BroadBonus * broad - ExtraPenalty * extra - SizePenalty * topic.Union.Count;

        // "How do I create/adjust ..." should land on the operation screen, not on a report about it.
        if (topic.Topic.Id.StartsWith("reports.", StringComparison.Ordinal)
            && !query.Any(ReportLikeConcepts.Contains)
            && query.Any(ActionConcepts.Contains))
            result -= 1.0;
        return result;
    }

    // Rare concepts count more than common ones; the lexicon can make a concept lighter or heavier.
    private double Weight(KnowledgeIndex index, string concept)
    {
        var frequency = index.DocumentFrequency.TryGetValue(concept, out var count) ? count : 1;
        return Math.Log(1 + (double)index.Topics.Count / frequency) * _lexicon.WeightOf(concept);
    }

    private static bool IsOverview(IndexedTopic topic) => topic.Topic.Id.EndsWith(".overview", StringComparison.Ordinal);

    private async Task<KnowledgeIndex> BuildIndexAsync()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ChatAssistant", "Knowledge", "ROCCOPOS_HELP.json");
        List<ChatAssistantHelpTopicDto> topics;
        await using (var stream = File.OpenRead(path))
        {
            topics = await JsonSerializer.DeserializeAsync<List<ChatAssistantHelpTopicDto>>(stream,
                         new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                     ?? new List<ChatAssistantHelpTopicDto>();
        }

        var indexed = new List<IndexedTopic>();
        var frequency = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var topic in topics)
        {
            var keywords = new List<HashSet<string>>();
            var union = new HashSet<string>(StringComparer.Ordinal);
            foreach (var keyword in topic.Keywords)
            {
                var parsed = _lexicon.Parse(keyword, allowFuzzy: false);
                var concepts = new HashSet<string>(parsed.Concepts, StringComparer.Ordinal);
                // Words the lexicon does not know (e.g. "Falcon") still match when typed literally.
                foreach (var word in parsed.Residual) concepts.Add(LiteralPrefix + ChatAssistantTextNormalizer.Normalize(word));
                if (concepts.Count == 0) continue;
                keywords.Add(concepts);
                union.UnionWith(concepts);
            }
            foreach (var concept in union) frequency[concept] = frequency.TryGetValue(concept, out var count) ? count + 1 : 1;
            indexed.Add(new IndexedTopic(topic, keywords, union));
        }
        return new KnowledgeIndex(indexed, frequency);
    }

    private sealed record IndexedTopic(ChatAssistantHelpTopicDto Topic, IReadOnlyList<HashSet<string>> Keywords, HashSet<string> Union);

    private sealed record KnowledgeIndex(IReadOnlyList<IndexedTopic> Topics, IReadOnlyDictionary<string, int> DocumentFrequency);
}
