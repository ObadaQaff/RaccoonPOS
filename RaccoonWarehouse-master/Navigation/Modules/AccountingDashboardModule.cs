using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Navigation.Modules
{
    public sealed class AccountingDashboardModule : IModuleDefinitionProvider
    {
        public const string Key = "Accounting";

        public string ModuleKey => Key;

        public Task<ModuleDefinition> GetDefinitionAsync()
        {
            return Task.FromResult(
                new ModuleDefinition(
                    Key,
                    UiText.T("المحاسبة", "Accounting"),
                    new[]
                    {
                        new ModuleGroupDefinition(
                            UiText.T("القيود والعمليات اليومية", "Daily entries & operations"),
                            new[]
                            {
                                new ModuleActionDefinition("Accounting.JournalEntry.Create", "قيد يومية يدوي",
                                    UiText.T("تسجيل قيد بنفسك (مدين = دائن) لحركة ليس لها سند أو لتصحيح خطأ.",
                                        "Record an entry yourself (debit = credit) for a movement with no document, or to fix a mistake.")),
                                new ModuleActionDefinition("Accounting.JournalEntries", "سجل القيود",
                                    UiText.T("كل القيود المرحّلة من الفواتير والسندات واليدوية، مع البحث والعكس والطباعة.",
                                        "All posted entries from invoices, vouchers and manual entries, with search, reversal and printing.")),
                                new ModuleActionDefinition("Accounting.Checks", UiText.T("الشيكات", "Checks"),
                                    UiText.T("متابعة الشيكات الواردة والصادرة وتغيير حالتها (إيداع، تحصيل، إرجاع).",
                                        "Track incoming and outgoing checks and change their status (deposit, collect, return).")),
                                new ModuleActionDefinition("Accounting.Operations", UiText.T("عمليات المحاسبة", "Accounting Operations"),
                                    UiText.T("متابعة الترحيل التلقائي للمستندات وإعادة العمليات التي فشلت.",
                                        "Monitor automatic posting of documents and retry failed operations."))
                            }),
                        new ModuleGroupDefinition(
                            UiText.T("التأسيس والإعداد", "Accounting setup"),
                            new[]
                            {
                                new ModuleActionDefinition("Accounting.Accounts", UiText.T("شجرة الحسابات", "Chart of Accounts"),
                                    UiText.T("إضافة وتعديل الحسابات والمجموعات وإعادة تفعيلها.",
                                        "Add and edit accounts and groups, and reactivate them.")),
                                new ModuleActionDefinition("Accounting.OpeningBalances", UiText.T("الأرصدة الافتتاحية", "Opening Balances"),
                                    UiText.T("أرصدة البداية للحسابات والعملاء والموردين عند بدء العمل على النظام.",
                                        "Starting balances for accounts, customers and suppliers when you start using the system.")),
                                new ModuleActionDefinition("Accounting.CostCenters", UiText.T("مراكز التكلفة", "Cost Centers"),
                                    UiText.T("توزيع الإيرادات والمصاريف حسب الفرع أو القسم لمعرفة ربح كل واحد.",
                                        "Split revenue and expenses by branch or department to see each one's profit."))
                            }),
                        new ModuleGroupDefinition(
                            UiText.T("الإقفال والمطابقة", "Closing & reconciliation"),
                            new[]
                            {
                                new ModuleActionDefinition("Accounting.FiscalYears", UiText.T("السنوات والفترات المالية", "Fiscal Years & Periods"),
                                    UiText.T("إنشاء السنة المالية، وإقفال الأشهر المنتهية، وإقفال السنة.",
                                        "Create the fiscal year, close finished months, and close the year.")),
                                new ModuleActionDefinition("Accounting.BankReconciliation", UiText.T("تسوية البنك", "Bank Reconciliation"),
                                    UiText.T("مطابقة كشف البنك مع حساب البنك في النظام واكتشاف الفروقات.",
                                        "Match the bank statement with the bank account in the system and find differences.")),
                                // Reports: hidden on this page, shown on the reports page.
                                new ModuleActionDefinition("Accounting.TrialBalance", "ميزان المراجعة"),
                                new ModuleActionDefinition("Accounting.GeneralLedger", "دفتر الأستاذ"),
                                new ModuleActionDefinition("Accounting.BalanceSheet", "الميزانية العمومية")
                            }),
                        new ModuleGroupDefinition(
                            UiText.T("التقارير", "Reports"),
                            new[]
                            {
                                new ModuleActionDefinition("Accounting.CustomerDebts", UiText.T("ذمم العملاء", "Customer Debts")),
                                new ModuleActionDefinition("Accounting.SupplierPayables", UiText.T("ذمم الموردين", "Supplier Payables")),
                                new ModuleActionDefinition("Accounting.PartyBalances", UiText.T("أرصدة العملاء والموردين", "Customer and Supplier Balances")),
                                new ModuleActionDefinition("Accounting.Aging", UiText.T("أعمار الذمم", "Receivables & Payables Aging")),
                                new ModuleActionDefinition("Accounting.VatReport", UiText.T("تقرير ضريبة المبيعات", "Sales Tax Report")),
                                new ModuleActionDefinition("Accounting.CostCenterProfit", UiText.T("الأرباح حسب مركز التكلفة", "Profit by Cost Center"))
                            })
                    }));
        }
    }
}
