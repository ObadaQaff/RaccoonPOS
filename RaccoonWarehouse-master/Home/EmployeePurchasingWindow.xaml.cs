using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RaccoonWarehouse
{
    /// <summary>
    /// Employee workspace launcher for the purchasing module. It only shows the
    /// actions it is given (already filtered by permissions in DashboardModuleRegistry);
    /// the owner re-checks session and permission on every click.
    /// </summary>
    public partial class EmployeePurchasingWindow : Window
    {
        private readonly Func<string, Task<bool>> _executeAction;
        private readonly List<PurchasingGroupItem> _allGroups;
        private bool _isBusy;

        private static readonly HashSet<string> ReportActionKeys = new(StringComparer.Ordinal)
        {
            "Reports.Purchase", "Reports.Sales", "product-sales-average", "below-min-stock",
            "customer-requests-report", "lost-customers-report",
            "Stocks.StockMovementsReport", "Stocks.InventoryMovementSummary", "Products.ProfitReport"
        };

        /// <param name="executeAction">Runs an action key. Returns false when the window must close (e.g. session ended).</param>
        public EmployeePurchasingWindow(ModuleDefinition definition, Func<string, Task<bool>> executeAction)
        {
            InitializeComponent();
            _executeAction = executeAction;

            Title = UiText.T("العمليات والتقارير", "Operations & Reports");
            HeaderTitleText.Text = UiText.T("العمليات والتقارير", "Operations & Reports");
            HeaderSubtitleText.Text = UiText.T("اختر العملية أو التقرير المطلوب", "Choose an operation or a report");
            CloseButton.Content = UiText.T("إغلاق", "Close");
            FilterAllChip.Content = UiText.T("الكل", "All");
            FilterOperationsChip.Content = UiText.T("العمليات", "Operations");
            FilterReportsChip.Content = UiText.T("التقارير", "Reports");
            SearchBox.ToolTip = UiText.T("ابحث باسم العملية أو التقرير", "Search by operation or report name");

            _allGroups = definition.Groups
                .Where(group => group.Actions.Count > 0)
                .Select(group => new PurchasingGroupItem(
                    group.Title,
                    group.Actions.Select(action => PurchasingActionItem.Create(action)).ToList()))
                .ToList();

            UiText.ApplyWindow(this);
            ApplyFilter();
            Loaded += (_, _) => SearchBox.Focus();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

        private void FilterChip_Checked(object sender, RoutedEventArgs e) => ApplyFilter();

        // Search by name/description, and show everything, operations only, or reports only.
        private void ApplyFilter()
        {
            // The chips raise Checked while the window is still being built.
            if (_allGroups == null || GroupsList == null)
                return;

            var query = SearchBox.Text?.Trim() ?? string.Empty;
            var reportsOnly = FilterReportsChip.IsChecked == true;
            var operationsOnly = FilterOperationsChip.IsChecked == true;

            var groups = _allGroups
                .Select(group => new PurchasingGroupItem(
                    group.Title,
                    group.Actions.Where(action =>
                            (!reportsOnly || action.IsReport)
                            && (!operationsOnly || !action.IsReport)
                            && (query.Length == 0
                                || action.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                                || action.Description.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
                        .ToList()))
                .Where(group => group.Actions.Count > 0)
                .ToList();

            GroupsList.ItemsSource = groups;
            EmptyStateText.Text = _allGroups.Count == 0
                ? UiText.T("لا توجد عمليات مشتريات متاحة لصلاحياتك.", "No purchasing operations are available for your permissions.")
                : UiText.T("لا توجد نتائج مطابقة للبحث.", "Nothing matches your search.");
            EmptyStatePanel.Visibility = groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void ActionTile_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || sender is not Button { Tag: string key })
                return;

            _isBusy = true;
            try
            {
                var keepOpen = await _executeAction(key);
                if (!keepOpen)
                    Close();
            }
            finally
            {
                _isBusy = false;
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

        public sealed record PurchasingGroupItem(string Title, IReadOnlyList<PurchasingActionItem> Actions);

        public sealed class PurchasingActionItem
        {
            private static readonly Brush BlueSoft = Frozen("#E3F2FB");
            private static readonly Brush BlueText = Frozen("#1478A8");
            private static readonly Brush TealSoft = Frozen("#DFF5F3");
            private static readonly Brush TealText = Frozen("#0E8C85");
            private static readonly Brush AmberSoft = Frozen("#FDF1DC");
            private static readonly Brush AmberText = Frozen("#B7791F");

            public string Key { get; init; } = string.Empty;
            public string Title { get; init; } = string.Empty;
            public string Description { get; init; } = string.Empty;
            public string Glyph { get; init; } = "\uE8A5";
            public bool IsReport { get; init; }
            public Brush IconBackground { get; init; } = BlueSoft;
            public Brush IconForeground { get; init; } = BlueText;

            public static PurchasingActionItem Create(ModuleActionDefinition action)
            {
                var (glyph, description, tone) = action.Key switch
                {
                    "Invoices.PurchaseReturn" => ("\uE7A7", UiText.T("إرجاع أصناف للمورد", "Return items to a supplier"), 2),
                    "PurchaseRequests.List" => ("\uE8FD", UiText.T("عرض وإنشاء طلبات الشراء", "View and create purchase requests"), 0),
                    "PurchaseOrders.Create" => ("\uE710", UiText.T("أمر شراء جديد لمورد", "New purchase order for a supplier"), 1),
                    "PurchaseOrders.List" => ("\uE73E", UiText.T("متابعة الأوامر واعتمادها", "Track and approve orders"), 0),
                    "GoodsReceipts.List" => ("\uE7B8", UiText.T("توثيق استلام البضاعة من الأوامر", "Record goods received against orders"), 1),
                    "Invoices.Purchase" => ("\uE8A5", UiText.T("فاتورة مشتريات جديدة", "New purchase invoice"), 1),
                    "CustomerRequests.List" => ("\uE8BD", UiText.T("متابعة طلبات العملاء", "Follow up customer requests"), 0),
                    "LostCustomers.List" => ("\uE716", UiText.T("متابعة العملاء المفقودين", "Follow up lost customers"), 0),
                    "Reports.Purchase" => ("\uE9D2", UiText.T("ملخص المشتريات حسب الفترة", "Purchases summary by period"), 0),
                    "product-sales-average" => ("\uE8EF", UiText.T("متوسط البيع لكل صنف", "Average sales per item"), 0),
                    "below-min-stock" => ("\uE7BA", UiText.T("أصناف تحتاج إعادة طلب", "Items that need reordering"), 2),
                    "customer-requests-report" => ("\uE9F9", UiText.T("إحصائيات طلبات العملاء", "Customer requests statistics"), 0),
                    "lost-customers-report" => ("\uE9F9", UiText.T("إحصائيات العملاء المفقودين", "Lost customers statistics"), 0),
                    "Reports.Sales" => ("\uE9D2", UiText.T("ملخص المبيعات حسب الفترة", "Sales summary by period"), 1),
                    "Stocks.StockMovementsReport" => ("\uE8AB", UiText.T("كل حركات الدخول والخروج بالتفصيل", "Every stock in/out movement in detail"), 0),
                    "Stocks.InventoryMovementSummary" => ("\uE8EF", UiText.T("ملخص حركة كل صنف خلال الفترة", "Movement summary per item for the period"), 0),
                    "Products.ProfitReport" => ("\uE9D9", UiText.T("صافي المبيعات والتكلفة والربح لكل صنف", "Net sales, cost and profit per item"), 1),
                    _ => ("\uE8A5", action.Description ?? string.Empty, 0)
                };

                return new PurchasingActionItem
                {
                    Key = action.Key,
                    Title = action.DisplayLabel,
                    Description = description,
                    Glyph = glyph,
                    IsReport = ReportActionKeys.Contains(action.Key),
                    IconBackground = tone switch { 1 => TealSoft, 2 => AmberSoft, _ => BlueSoft },
                    IconForeground = tone switch { 1 => TealText, 2 => AmberText, _ => BlueText }
                };
            }

            private static Brush Frozen(string hex)
            {
                var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
                brush.Freeze();
                return brush;
            }
        }
    }
}
