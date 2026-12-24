using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Invoices;
using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.ChatAssistant;
using RaccoonWarehouse.Domain.ChatAssistant.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Invoices.DTOs;
using RaccoonWarehouse.Domain.Reports.Financial.Filters;
using System.Text.Json;

namespace RaccoonWarehouse.Application.Service.ChatAssistant;

public sealed class ChatAssistantDataService : IChatAssistantDataService
{
    private readonly IProductService _products;
    private readonly IStockReportService _stockReports;
    private readonly IUserService _users;
    private readonly IInvoiceService _invoices;
    private readonly UserStatementService _statements;
    private readonly IUserSession _userSession;
    private readonly ChatAssistantLexicon _lexicon;
    private readonly ChatAssistantPermissionGuard _guard;

    public ChatAssistantDataService(
        IProductService products,
        IStockReportService stockReports,
        IUserService users,
        IInvoiceService invoices,
        UserStatementService statements,
        IUserSession userSession,
        ChatAssistantLexicon lexicon,
        ChatAssistantPermissionGuard guard)
    {
        _products = products;
        _stockReports = stockReports;
        _users = users;
        _invoices = invoices;
        _statements = statements;
        _userSession = userSession;
        _lexicon = lexicon;
        _guard = guard;
    }

    public async Task<ChatAssistantDataResultDto?> FindDataAsync(string question, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var parsed = _lexicon.Parse(question);
        // "How / what is / why" questions are answered by the help topics, not by live data.
        if (parsed.HasAnyIntent("how", "explain", "why")) return null;

        if (IsBalanceQuestion(parsed)) return await FindBalanceAsync(parsed, cancellationToken);
        if (IsSalesSummaryQuestion(parsed)) return await FindSalesSummaryAsync(parsed, cancellationToken);
        if (IsInvoiceLookupQuestion(parsed)) return await FindInvoicesAsync(parsed, cancellationToken);
        if (IsStockQuestion(parsed)) return await FindStockAsync(parsed, cancellationToken);
        if (IsProductLookupQuestion(parsed)) return await FindProductsAsync(parsed, cancellationToken);
        return null;
    }

    private bool IsCustomer => (_userSession.CurrentRole ?? UserRole.Customer) == UserRole.Customer;

    private async Task<ChatAssistantDataResultDto?> FindBalanceAsync(ChatAssistantParsedQuestion parsed, CancellationToken cancellationToken)
    {
        var term = parsed.SearchTerm;
        // A customer sees only their own balance; staff need access to customer profiles.
        var isOwnBalance = IsCustomer;
        if (!isOwnBalance && !_guard.CanView("Customers.CustomerProfiles")) return Denied("customer balance", term);
        var userId = _userSession.CurrentUserId;
        if (!isOwnBalance)
        {
            var users = await _users.GetAllAsync();
            var customer = users.Data?.FirstOrDefault(x => x.Role == UserRole.Customer &&
                (!string.IsNullOrWhiteSpace(term) && (x.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)));
            userId = customer?.Id;
        }

        if (userId is not int id || id <= 0) return Empty("customer balance", term, "Customers.List", "Open customers", "فتح العملاء");
        var balance = await _statements.GetCurrentBalanceAsync(id);
        var user = await _users.GetByIdAsync(id);
        var data = new { Customer = user.Data?.Name, Balance = balance, UserId = id };
        return Result("customer balance", term, data, "Customers.List", "Open customers", "فتح العملاء");
    }

    private async Task<ChatAssistantDataResultDto?> FindInvoicesAsync(ChatAssistantParsedQuestion parsed, CancellationToken cancellationToken)
    {
        var isOwn = IsCustomer;
        var term = parsed.SearchTerm;
        if (!isOwn && !_guard.CanView("Sales.SalesInvoices")) return Denied("sales invoices", term);
        var invoiceNumber = term.Length > 0 && term.All(char.IsDigit) ? term : null;
        var customerName = isOwn ? _userSession.CurrentUser?.Name : invoiceNumber == null && term.Length > 0 ? term : null;
        var result = await _invoices.SearchSalesInvoicesAsync(invoiceNumber, customerName, null, null, true, null, null);
        var rows = result.Data?.Take(20).Select(x => new
        {
            x.Id,
            x.InvoiceNumber,
            Customer = x.Customer?.Name,
            x.TotalAmount,
            x.PaymentType,
            x.Status,
            x.CreatedDate
        }).Cast<object>().ToList() ?? new List<object>();
        return Result("sales invoices", term, rows, "invoice-search", "Open invoice search", "فتح بحث الفواتير");
    }

    private async Task<ChatAssistantDataResultDto?> FindSalesSummaryAsync(ChatAssistantParsedQuestion parsed, CancellationToken cancellationToken)
    {
        var term = parsed.SearchTerm;
        if (!_guard.CanOpen("Reports.Sales")) return Denied("sales summary", term);
        var (from, to) = GetDateRange(parsed);
        // Same "longest period" limit as the sales report window.
        if (_guard.ReportMinDate("Sales.SalesReports.Sales") is DateTime minDate)
        {
            if (to < minDate) return Denied("sales summary", term);
            if (from < minDate) from = minDate;
        }
        var result = await _invoices.GetSalesReportAsync(new FinancialSummaryFilterDto { From = from, To = to, IncludeReturns = true });
        if (!result.Success) return Empty("sales summary", term, "sales-report", "Open sales report", "فتح تقرير المبيعات");
        var data = new { From = from, To = to, result.Data.summary, InvoiceCount = result.Data.rows.Count };
        return Result("sales summary", term, data, "sales-report", "Open sales report", "فتح تقرير المبيعات");
    }

    private async Task<ChatAssistantDataResultDto?> FindProductsAsync(ChatAssistantParsedQuestion parsed, CancellationToken cancellationToken)
    {
        var search = parsed.SearchTerm;
        if (!_guard.CanView("Inventory.Products")) return Denied("products", search);
        var canSeeCost = _guard.CanSeeCost;
        var result = await _products.GetAllAsync();
        var products = result.Data?.Where(x => !x.IsDeleted && (string.IsNullOrWhiteSpace(search) ||
                (x.Name?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                x.ITEMCODE?.ToString().Contains(search, StringComparison.OrdinalIgnoreCase) == true))
            .Take(15).Select(x => new
            {
                x.Id,
                x.Name,
                Barcode = x.ITEMCODE,
                SalePrice = x.DefaultSalePrice,
                // Purchase price follows the same "view cost and profit" permission as the product screens.
                PurchasePrice = canSeeCost ? (object?)x.DefaultPurchasePrice : null,
                x.Description
            }).Cast<object>().ToList() ?? new List<object>();
        return Result("products", search, products, "Products.List", "Open products", "فتح المنتجات");
    }

    private async Task<ChatAssistantDataResultDto?> FindStockAsync(ChatAssistantParsedQuestion parsed, CancellationToken cancellationToken)
    {
        var search = parsed.SearchTerm;
        if (!_guard.CanOpen("current-stock")) return Denied("stock", search);
        var rows = await _stockReports.GetCurrentStockAsync(string.IsNullOrWhiteSpace(search) ? null : search);
        var stock = rows.Take(25).Select(x => new { x.ProductId, x.ProductName, x.ITEMCODE, x.UnitName, x.Quantity, x.MinimumQuantity, x.SalePrice, x.IsLowStock, x.NearestExpiryDate }).Cast<object>().ToList();
        return Result("stock", search, stock, "current-stock", "Open current stock", "فتح المخزون الحالي");
    }

    private ChatAssistantDataResultDto Empty(string type, string query, string actionKey, string actionEn, string actionAr) => Result(type, query, Array.Empty<object>(), actionKey, actionEn, actionAr);

    private static ChatAssistantDataResultDto Denied(string type, string query) => new()
    {
        Type = type, Query = query, DataJson = "[]", IsDenied = true
    };

    private static ChatAssistantDataResultDto Result(string type, string query, object data, string actionKey, string actionEn, string actionAr) => new()
    {
        Type = type, Query = query, DataJson = JsonSerializer.Serialize(data), ActionKey = actionKey, ActionLabelEn = actionEn, ActionLabelAr = actionAr
    };

    // "رصيد زبون احمد", "قديش عليه محمد", "customer balance" - but not stock balances or the trial balance.
    private static bool IsBalanceQuestion(ChatAssistantParsedQuestion q) =>
        q.Has("balance") &&
        !q.HasAny("stock", "stocktake", "quantity", "trial_balance", "balance_sheet", "opening", "account", "chart", "ledger", "supplier", "create", "edit", "delete");

    // "كم بعنا اليوم", "مبيعات الشهر", "sales this week".
    private static bool IsSalesSummaryQuestion(ChatAssistantParsedQuestion q) =>
        q.Has("sales") &&
        !q.HasAny("return", "invoice", "create", "product", "deferred", "discount", "profit", "delegate") &&
        q.HasAny("howmuch", "today", "yesterday", "week", "month", "year", "summary");

    // "ابحث عن فاتورة 1520", "show invoice details".
    private static bool IsInvoiceLookupQuestion(ChatAssistantParsedQuestion q) =>
        q.Has("invoice") &&
        !q.HasAny("create", "return", "purchase", "hold", "resume", "edit", "delete", "post", "print", "discount", "tax", "einvoice", "profit") &&
        (q.HasAny("search", "show", "details", "number") || q.SearchTerm.Any(char.IsDigit));

    // "كم الكمية من بنادول", "is panadol in stock".
    private static bool IsStockQuestion(ChatAssistantParsedQuestion q) =>
        q.HasAny("stock", "quantity", "available") &&
        !(q.Has("insufficient") && q.SearchTerm.Length == 0) &&
        !q.HasAny("create", "enter", "out", "adjust", "correct", "edit", "delete", "transfer", "voucher", "report", "movement",
            "valuation", "stocktake", "difference", "minimum", "expiry", "inactive", "export", "warehouse", "date");

    // "سعر بنادول", "barcode of panadol".
    private static bool IsProductLookupQuestion(ChatAssistantParsedQuestion q) =>
        q.HasAny("product", "price", "barcode") &&
        !(q.Has("partial") && q.SearchTerm.Length == 0) &&
        !q.HasAny("create", "edit", "delete", "report", "list", "category", "subcategory", "brand", "unit", "profit", "cost", "pos", "offer") &&
        (q.HasAny("search", "show", "details", "price", "barcode", "available", "howmuch") || q.HasIntent("what"));

    private static (DateTime From, DateTime To) GetDateRange(ChatAssistantParsedQuestion q)
    {
        var today = DateTime.Today;
        var endOfToday = today.AddDays(1).AddTicks(-1);
        if (q.Has("today")) return (today, endOfToday);
        if (q.Has("yesterday")) return (today.AddDays(-1), today.AddTicks(-1));
        if (q.Has("week")) return (today.AddDays(-6), endOfToday);
        if (q.Has("month")) return (new DateTime(today.Year, today.Month, 1), endOfToday);
        if (q.Has("year")) return (new DateTime(today.Year, 1, 1), endOfToday);
        return (today.AddDays(-30), endOfToday);
    }
}
