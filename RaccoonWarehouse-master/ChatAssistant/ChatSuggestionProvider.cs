using RaccoonWarehouse.Application.Service.ChatAssistant;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.ChatAssistant;
using RaccoonWarehouse.Domain.ChatAssistant.DTOs;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.ChatAssistant;

// Picks the suggestion chips: quick chips by current screen or role, and related topics after an answer.
// Every chip is a help topic the user is allowed to open; clicking it asks the engine for that topic directly.
public sealed class ChatSuggestionProvider
{
    private const int QuickCount = 4;
    private const int RelatedCount = 3;

    // Dashboard module key → starter topics (missing ids are skipped).
    private static readonly IReadOnlyDictionary<string, string[]> ScreenTopics = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Sales"] = new[] { "invoices.sales", "invoices.sales-return", "invoices.search", "pos.new-sale" },
        ["PurchaseOrders"] = new[] { "purchasing.overview", "purchasing.order-create", "purchasing.goods-receipt", "invoices.purchase" },
        ["Insurance"] = new[] { "insurance.overview", "insurance.pos-sale", "insurance.claims", "insurance.settlements" },
        ["Products"] = new[] { "products.create", "products.pricing", "products.barcode", "stocks.lots" },
        ["Categories"] = new[] { "categories.create", "subcategories.create", "categories.manage" },
        ["Brands"] = new[] { "brands.create", "brands.manage", "units.create" },
        ["Warehouses"] = new[] { "warehouses.create", "stocks.in", "stocks.out", "stocks.stocktake" },
        ["Settings"] = new[] { "settings.permissions", "settings.features", "settings.refund-code", "settings.dashboard-appearance" },
        ["Customers"] = new[] { "customers.create", "suppliers.create", "customers.credit-limit", "customer-requests.manage" },
        ["Delegates"] = new[] { "delegates.overview", "delegates.orders", "delegates.collections", "delegates.van" },
        ["Accounting"] = new[] { "accounting.overview", "accounting.journal-create", "accounting.trial-balance", "accounting.opening-balances" },
        ["Reports"] = new[] { "reports.overview", "reports.sales", "reports.profit-loss", "reports.below-minimum" },
        ["Employees"] = new[] { "employees.list", "employees.shifts", "settings.employees" },
        ["HR"] = new[] { "hr.attendance", "hr.leaves", "hr.payroll", "hr.holidays" },
        ["GoalsTasks"] = new[] { "goals.manage", "tasks.my", "tasks.team", "tasks.routines" },
        ["Users"] = new[] { "users.create", "users.search-edit", "settings.permissions" }
    };

    private static readonly string[] ManagerTopics = { "reports.sales", "reports.below-minimum", "accounting.overview", "settings.permissions" };
    private static readonly string[] HrTopics = { "hr.attendance", "hr.leaves", "hr.payroll", "employees.shifts" };
    private static readonly string[] DelegateTopics = { "delegates.orders", "delegates.collections", "delegates.van", "delegates.customers" };
    private static readonly string[] SellerTopics = { "pos.new-sale", "pos.return", "pos.close-session", "pos.shortcuts" };

    private readonly IChatAssistantKnowledgeService _knowledge;
    private readonly ChatAssistantPermissionGuard _guard;
    private readonly IUserSession _session;

    public ChatSuggestionProvider(IChatAssistantKnowledgeService knowledge, ChatAssistantPermissionGuard guard, IUserSession session)
    {
        _knowledge = knowledge;
        _guard = guard;
        _session = session;
    }

    public async Task<IReadOnlyList<ChatSuggestionDto>> GetQuickAsync(string? screenKey, bool isArabic)
    {
        var ids = screenKey != null && ScreenTopics.TryGetValue(screenKey, out var screenIds) ? screenIds : RoleTopics();
        var topics = await _knowledge.GetTopicsAsync();
        return ids
            .Select(id => topics.FirstOrDefault(topic => string.Equals(topic.Id, id, StringComparison.OrdinalIgnoreCase)))
            .Where(topic => topic != null && IsAllowed(topic))
            .Take(QuickCount)
            .Select(topic => ToSuggestion(topic!, isArabic))
            .ToList();
    }

    // Nearest topics of the same section (HELP order keeps sections together).
    public async Task<IReadOnlyList<ChatSuggestionDto>> GetRelatedAsync(string topicId, bool isArabic)
    {
        var topics = await _knowledge.GetTopicsAsync();
        var index = topics.ToList().FindIndex(topic => string.Equals(topic.Id, topicId, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return Array.Empty<ChatSuggestionDto>();
        var section = SectionOf(topics[index].Id);
        return topics
            .Select((topic, position) => (Topic: topic, Distance: Math.Abs(position - index)))
            .Where(item => item.Distance > 0 && SectionOf(item.Topic.Id) == section && IsAllowed(item.Topic))
            .OrderBy(item => item.Distance)
            .Take(RelatedCount)
            .Select(item => ToSuggestion(item.Topic, isArabic))
            .ToList();
    }

    private string[] RoleTopics() => _session.CurrentRole switch
    {
        UserRole.Admin or UserRole.Manager => ManagerTopics,
        UserRole.HR => HrTopics,
        UserRole.Delegate => DelegateTopics,
        _ => SellerTopics
    };

    // Same rule as the card's open button; topics with no screen are general help and always allowed.
    private bool IsAllowed(ChatAssistantHelpTopicDto topic) => string.IsNullOrWhiteSpace(topic.ActionKey) || _guard.CanOpen(topic.ActionKey);

    private static string SectionOf(string id)
    {
        var dot = id.IndexOf('.');
        return dot < 0 ? id : id[..dot];
    }

    private static ChatSuggestionDto ToSuggestion(ChatAssistantHelpTopicDto topic, bool isArabic) => new()
    {
        Label = isArabic ? topic.TitleAr : topic.TitleEn,
        Prompt = LocalChatAssistantService.TopicPromptPrefix + topic.Id
    };
}
