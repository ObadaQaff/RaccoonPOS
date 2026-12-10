using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Application.Service.FinancialTransactions;

public sealed record FinancialReasonOption(string Code, string ArabicName, string EnglishName, bool RequiresCustomer, bool RequiresSupplier)
{
    public string DisplayName => $"{ArabicName} / {EnglishName}";
}

public static class FinancialReasonCatalog
{
    public static IReadOnlyList<FinancialReasonOption> Payments { get; } =
    [
        new(FinancialReasonCode.SupplierDebtPayment, "سداد ذمم مورد", "Supplier debt payment", false, true),
        new(FinancialReasonCode.OtherExpense, "مصروفات أخرى", "Other expenses", false, false),
        new(FinancialReasonCode.EmployeeAdvance, "سلفة موظف", "Employee advance", false, false),
        new(FinancialReasonCode.DefaultPayment, "مصروفات عامة - افتراضي", "General expense - default", false, false)
    ];

    public static IReadOnlyList<FinancialReasonOption> Receipts { get; } =
    [
        new(FinancialReasonCode.CustomerDebtReceipt, "قبض ذمم عميل", "Customer debt receipt", true, false),
        new(FinancialReasonCode.SupplierRefund, "ردية من مورد", "Supplier refund", false, true),
        new(FinancialReasonCode.OtherReceipt, "قبض آخر", "Other receipt", false, false),
        new(FinancialReasonCode.OwnerFunding, "تمويل من المالك", "Owner funding", false, false),
        new(FinancialReasonCode.DefaultReceipt, "ذمم مدينة أخرى - افتراضي", "Other receivables - default", false, false)
    ];
}
