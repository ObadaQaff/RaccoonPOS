using RaccoonWarehouse.Core.ChatAssistant;
using RaccoonWarehouse.Domain.ChatAssistant.DTOs;
using System.Text;
using System.Text.Json;

namespace RaccoonWarehouse.Application.Service.ChatAssistant;

// Fully local assistant: understands the question with the lexicon, answers from the help
// file or from live data, and never shows what the user's permissions do not allow.
public sealed class LocalChatAssistantService : IChatAssistantService
{
    public const string TopicPromptPrefix = "#topic:";

    private readonly IChatAssistantKnowledgeService _knowledge;
    private readonly IChatAssistantDataService _data;
    private readonly ChatAssistantLexicon _lexicon;
    private readonly ChatAssistantPermissionGuard _guard;

    public LocalChatAssistantService(
        IChatAssistantKnowledgeService knowledge,
        IChatAssistantDataService data,
        ChatAssistantLexicon lexicon,
        ChatAssistantPermissionGuard guard)
    {
        _knowledge = knowledge;
        _data = data;
        _lexicon = lexicon;
        _guard = guard;
    }

    public Task<ChatMessageDto> GetResponseAsync(string message, CancellationToken cancellationToken = default)
        => GetResponseAsync(message, null, cancellationToken);

    public async Task<ChatMessageDto> GetResponseAsync(string message, string? previousTopicId, CancellationToken cancellationToken = default)
    {
        message = message?.Trim() ?? string.Empty;
        var isArabic = message.Any(character => character is >= '\u0600' and <= '\u06ff');

        // A "did you mean" button sends the topic id directly.
        if (message.StartsWith(TopicPromptPrefix, StringComparison.Ordinal))
        {
            var chosen = await _knowledge.GetTopicAsync(message[TopicPromptPrefix.Length..], cancellationToken);
            return chosen == null ? BuildUnknownResponse(isArabic, Array.Empty<ChatAssistantHelpTopicDto>()) : BuildTopicResponse(chosen, isArabic, Array.Empty<string>());
        }

        var parsed = _lexicon.Parse(message);
        if (parsed.Concepts.Count == 0 && parsed.Residual.Count <= 1)
        {
            if (parsed.HasIntent("greet")) return BuildGreetingResponse(isArabic);
            if (parsed.HasIntent("thanks")) return BuildThanksResponse(isArabic);
        }

        var liveData = await _data.FindDataAsync(message, cancellationToken);
        if (liveData is { IsDenied: true }) return BuildDeniedDataResponse(liveData, isArabic);
        if (liveData != null) return BuildOfflineDataResponse(liveData, isArabic);

        var match = await _knowledge.FindMatchesAsync(message, previousTopicId, cancellationToken);
        if (match.Best == null) return BuildUnknownResponse(isArabic, match.Alternatives);
        if (match.IsAmbiguous) return BuildClarifyResponse(match.Best, match.Alternatives, isArabic);
        return BuildTopicResponse(match.Best, isArabic, match.Intents);
    }

    private ChatMessageDto BuildTopicResponse(ChatAssistantHelpTopicDto topic, bool isArabic, IReadOnlyList<string> intents)
    {
        var builder = new StringBuilder().AppendLine(isArabic ? topic.TitleAr : topic.TitleEn).AppendLine();

        var what = isArabic ? topic.WhatAr : topic.WhatEn;
        var why = isArabic ? topic.WhyAr : topic.WhyEn;
        var asksMeaning = intents.Contains("explain") || intents.Contains("what") || intents.Contains("why");
        if (!string.IsNullOrWhiteSpace(what) && (asksMeaning || string.IsNullOrWhiteSpace(why)))
            builder.AppendLine((isArabic ? "ما هو؟ " : "What is it? ") + what).AppendLine();
        if (!string.IsNullOrWhiteSpace(why))
            builder.AppendLine((isArabic ? "لماذا نستخدمه؟ " : "Why use it? ") + why).AppendLine();

        var steps = isArabic ? topic.StepsAr : topic.StepsEn;
        if (steps.Count > 0)
        {
            builder.AppendLine(isArabic ? "الخطوات:" : "Steps:");
            builder.Append(string.Join(Environment.NewLine, steps.Select((step, index) => $"{index + 1}. {step}")));
        }

        // The open button appears only when the sidebar would also allow the screen.
        var canOpen = _guard.CanOpen(topic.ActionKey);
        if (!string.IsNullOrWhiteSpace(topic.ActionKey) && !canOpen)
        {
            builder.AppendLine().AppendLine().Append(isArabic
                ? "ملاحظة: ليس لديك صلاحية لفتح هذه الشاشة. يمكنك طلبها من مدير النظام."
                : "Note: you do not have permission to open this screen. Ask your system administrator for access.");
        }

        return new ChatMessageDto
        {
            Text = builder.ToString().TrimEnd(),
            TopicId = topic.Id,
            ActionKey = canOpen ? topic.ActionKey : null,
            ActionLabel = canOpen ? (isArabic ? topic.ActionLabelAr : topic.ActionLabelEn) : null
        };
    }

    private static ChatMessageDto BuildClarifyResponse(ChatAssistantHelpTopicDto best, IReadOnlyList<ChatAssistantHelpTopicDto> alternatives, bool isArabic) => new()
    {
        Text = isArabic ? "سؤالك قريب من أكثر من موضوع، أي واحد تقصد؟" : "Your question fits more than one topic. Which one do you mean?",
        Suggestions = new[] { best }.Concat(alternatives).Select(topic => ToSuggestion(topic, isArabic)).ToList()
    };

    private static ChatSuggestionDto ToSuggestion(ChatAssistantHelpTopicDto topic, bool isArabic) => new()
    {
        Label = isArabic ? topic.TitleAr : topic.TitleEn,
        Prompt = TopicPromptPrefix + topic.Id
    };

    private static ChatMessageDto BuildDeniedDataResponse(ChatAssistantDataResultDto data, bool isArabic)
    {
        var (arabic, english) = data.Type switch
        {
            "stock" => ("كميات المخزون", "stock quantities"),
            "products" => ("بيانات الأصناف", "product details"),
            "sales summary" => ("ملخص المبيعات", "the sales summary"),
            "sales invoices" => ("فواتير المبيعات", "sales invoices"),
            "customer balance" => ("أرصدة العملاء", "customer balances"),
            _ => ("هذه البيانات", "this data")
        };
        return new ChatMessageDto
        {
            Text = isArabic
                ? $"عذراً، ليس لديك صلاحية لعرض {arabic}. يمكنك طلب الصلاحية من مدير النظام."
                : $"Sorry, you do not have permission to view {english}. Ask your system administrator for access."
        };
    }

    private static ChatMessageDto BuildOfflineDataResponse(ChatAssistantDataResultDto data, bool isArabic)
    {
        string formatted;
        try
        {
            using var document = JsonDocument.Parse(data.DataJson);
            formatted = FormatOfflineData(document.RootElement);
        }
        catch (JsonException)
        {
            formatted = data.DataJson;
        }

        if (string.IsNullOrWhiteSpace(formatted))
            formatted = isArabic ? "لم أجد سجلات مطابقة." : "No matching records were found.";

        return new ChatMessageDto
        {
            Text = isArabic
                ? $"بيانات من النظام ({data.Type}):\n\n{formatted}"
                : $"System data ({data.Type}):\n\n{formatted}",
            ActionKey = data.ActionKey,
            ActionLabel = isArabic ? data.ActionLabelAr : data.ActionLabelEn
        };
    }

    private static ChatMessageDto BuildGreetingResponse(bool isArabic) => new()
    {
        Text = isArabic
            ? "أهلاً بك! يمكنني مساعدتك في استخدام ROCCOPOS، والبحث في بيانات النظام المتاحة لك."
            : "Hello! I can help you use ROCCOPOS and search the system data available to you."
    };

    private static ChatMessageDto BuildThanksResponse(bool isArabic) => new()
    {
        Text = isArabic ? "العفو! أنا هنا متى احتجتني." : "You're welcome! I'm here whenever you need me."
    };

    private static ChatMessageDto BuildUnknownResponse(bool isArabic, IReadOnlyList<ChatAssistantHelpTopicDto> closest) => new()
    {
        IsUnknown = true,
        Text = closest.Count > 0
            ? (isArabic ? "لم أفهم السؤال تماماً. هل تقصد أحد هذه المواضيع؟" : "I didn't fully understand. Did you mean one of these?")
            : (isArabic
                ? "لم أفهم السؤال بعد. جرّب السؤال عن إضافة منتج، المخزون، فاتورة، رصيد عميل، أو تقرير مبيعات."
                : "I’m not sure what you mean yet. Try asking about adding a product, stock, an invoice, a customer balance, or a sales report."),
        Suggestions = closest.Select(topic => ToSuggestion(topic, isArabic)).ToList()
    };

    private static string FormatOfflineData(JsonElement element)
    {
        var lines = new List<string>();
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                lines.Add(item.ValueKind == JsonValueKind.Object
                    ? $"- {FormatObjectInline(item)}"
                    : $"- {FormatJsonValue(item)}");
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                lines.Add($"{Humanize(property.Name)}: {FormatJsonValue(property.Value)}");
            }
        }
        else
        {
            lines.Add(FormatJsonValue(element));
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string FormatObjectInline(JsonElement element)
    {
        return string.Join(" | ", element.EnumerateObject().Select(property =>
            $"{Humanize(property.Name)}: {FormatJsonValue(property.Value)}"));
    }

    private static string FormatJsonValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? string.Empty,
        JsonValueKind.Number => element.GetRawText(),
        JsonValueKind.True => "Yes",
        JsonValueKind.False => "No",
        JsonValueKind.Null => "-",
        JsonValueKind.Array or JsonValueKind.Object => FormatOfflineData(element),
        _ => element.GetRawText()
    };

    private static string Humanize(string value)
    {
        var builder = new StringBuilder(value.Length + 8);
        foreach (var character in value)
        {
            if (char.IsUpper(character) && builder.Length > 0) builder.Append(' ');
            builder.Append(character);
        }
        return char.ToUpperInvariant(builder[0]) + builder.ToString(1, builder.Length - 1);
    }
}
