using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Reports.Accounting.Dtos;
using RaccoonWarehouse.Domain.Reports.Accounting.Filters;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Pdf;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Vouchers;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ClosedXML.Excel;
using Microsoft.Win32;
using RaccoonWarehouse.Helpers.Printing;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Accounting
{
    public sealed class PartyBalanceColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var balance = value is decimal amount ? amount : 0m;
            return balance > 0m
                ? new SolidColorBrush(Color.FromRgb(220, 38, 38))
                : balance < 0m
                    ? new SolidColorBrush(Color.FromRgb(22, 163, 74))
                    : new SolidColorBrush(Color.FromRgb(107, 114, 128));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public partial class PartyBalanceReport : Window
    {
        private readonly IPartyBalanceReportService _reportService;
        private readonly ILoadingService _loadingService;
        private UserRole _role = UserRole.Customer;
        private bool _combinedMode;
        private bool _initialized;

        public PartyBalanceReport(IPartyBalanceReportService reportService, ILoadingService loadingService)
        {
            _reportService = reportService;
            _loadingService = loadingService;

            InitializeComponent();
            UiText.ApplyWindow(this);
            Loaded += PartyBalanceReport_Loaded;
        }

        public void Initialize(UserRole role)
        {
            if (role is not UserRole.Customer and not UserRole.Supplier)
                throw new ArgumentOutOfRangeException(nameof(role));
            _combinedMode = false;
            _role = role;
            _initialized = true;
            ApplyLocalizedText();
        }

        public void InitializeCombined()
        {
            _combinedMode = true;
            _role = UserRole.Customer;
            _initialized = true;
            ApplyLocalizedText();
        }

        private async void PartyBalanceReport_Loaded(object sender, RoutedEventArgs e)
        {
            AsOfDatePicker.SelectedDate = DateTime.Today;
            ApplyLocalizedText();
            if (_initialized)
                await GenerateAsync();
        }

        private void ApplyLocalizedText()
        {
            var isCustomer = _role == UserRole.Customer;
            Title = _combinedMode
                ? UiText.T("أرصدة العملاء والموردين", "Accounts Balances")
                : isCustomer ? UiText.T("ذمم العملاء", "Customer Debts") : UiText.T("ذمم الموردين", "Supplier Payables");
            TitleText.Text = Title;
            SubtitleText.Text = _combinedMode
                ? UiText.T("الأرصدة المستحقة على العملاء والمستحقة للموردين حتى التاريخ المحدد.", "Accounts balances based on posted movements through the selected date.")
                : isCustomer
                ? UiText.T("الأرصدة المستحقة على العملاء حتى التاريخ المحدد.", "Customer balances owed to us through the selected date.")
                : UiText.T("الأرصدة المستحقة للموردين حتى التاريخ المحدد.", "Supplier balances owed by us through the selected date.");
            TotalLabelText.Text = UiText.T("إجمالي المستحق", "Total outstanding");
            AsOfLabelText.Text = UiText.T("حتى تاريخ", "As of date");
            SearchLabelText.Text = UiText.T("بحث بالاسم أو الهاتف", "Name or phone");
            RoleFilterLabelText.Text = UiText.T("\u0646\u0648\u0639 \u0627\u0644\u0645\u0633\u062a\u062e\u062f\u0645", "User role");
            BalanceFilterLabelText.Text = UiText.T("مقارنة الرصيد", "Balance amount");
            ((ComboBoxItem)RoleFilterComboBox.Items[0]).Content = UiText.T("\u0627\u0644\u0643\u0644", "All");
            ((ComboBoxItem)RoleFilterComboBox.Items[1]).Content = UiText.T("\u0639\u0645\u064a\u0644", "Customer");
            ((ComboBoxItem)RoleFilterComboBox.Items[2]).Content = UiText.T("\u0645\u0648\u0631\u062f", "Supplier");
            ((ComboBoxItem)BalanceFilterComboBox.Items[0]).Content = UiText.T("\u0627\u0644\u0643\u0644", "All");
            ((ComboBoxItem)BalanceFilterComboBox.Items[1]).Content = UiText.T("أكبر من صفر", "More than zero");
            ((ComboBoxItem)BalanceFilterComboBox.Items[2]).Content = UiText.T("يساوي صفر", "Equal to zero");
            ((ComboBoxItem)BalanceFilterComboBox.Items[3]).Content = UiText.T("أقل من صفر", "Less than zero");
            OutstandingOnlyCheckBox.Content = UiText.T("المستحق فقط", "Outstanding only");
            GenerateButton.Content = UiText.T("عرض التقرير", "Account Balance");
            ExportExcelButton.Content = UiText.T("تصدير Excel", "Export Excel");
            PrintButton.Content = UiText.T("طباعة", "Print");
            CloseButton.Content = UiText.T("إغلاق", "Close");
            ReceivePaymentButton.Content = isCustomer
                ? UiText.T("تحصيل دفعة", "Receive payment")
                : UiText.T("دفع للمورد", "Pay supplier");
            ReceivePaymentButton.Visibility = _combinedMode ? Visibility.Collapsed : Visibility.Visible;
            RoleFilterPanel.Visibility = _combinedMode ? Visibility.Visible : Visibility.Collapsed;
            HintText.Text = UiText.T("انقر مرتين على أي صف لعرض كشف الحساب التفصيلي.", "Double-click a row to open its detailed statement.");
            PartyTypeColumn.Visibility = _combinedMode ? Visibility.Visible : Visibility.Collapsed;
            PartyTypeColumn.Header = UiText.T("النوع", "Party type");
            NameColumn.Header = _combinedMode ? UiText.T("الاسم", "Name") : isCustomer ? UiText.T("اسم العميل", "Customer name") : UiText.T("اسم المورد", "Supplier name");
            PhoneColumn.Header = UiText.T("الهاتف", "Phone");
            DebitColumn.Header = UiText.T("إجمالي المدين", "Total debit");
            CreditColumn.Header = UiText.T("إجمالي الدائن", "Total credit");
            BalanceColumn.Header = UiText.T("الرصيد المستحق", "Outstanding balance");
            LastMovementColumn.Header = UiText.T("آخر حركة", "Last movement");
        }

        private async void GenerateButton_Click(object sender, RoutedEventArgs e) => await GenerateAsync();

        private async System.Threading.Tasks.Task GenerateAsync()
        {
            try
            {
                if (AsOfDatePicker.SelectedDate == null)
                {
                    MessageBox.Show(UiText.T("يرجى اختيار التاريخ.", "Please select a date."));
                    return;
                }
                _loadingService.Show();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                var roleFilter = RoleFilterComboBox.SelectedValue?.ToString() ?? "all";
                var filter = new PartyBalanceFilterDto
                {
                    Role = roleFilter == "supplier" ? UserRole.Supplier : _role,
                    AsOfDate = AsOfDatePicker.SelectedDate.Value,
                    Search = SearchTextBox.Text,
                    OutstandingOnly = OutstandingOnlyCheckBox.IsChecked == true,
                    BalanceFilter = BalanceFilterComboBox.SelectedValue?.ToString() ?? "all"
                };
                var result = _combinedMode && roleFilter == "all"
                    ? await _reportService.GetCombinedAsync(filter)
                    : await _reportService.GetAsync(filter);
                if (!result.Success || result.Data == null)
                {
                    MessageBox.Show(result.Message ?? UiText.T("تعذر تحميل التقرير.", "Failed to load the report."));
                    return;
                }
                var rows = result.Data.Rows;
                var totalOutstanding = result.Data.TotalOutstanding;
                var outstandingCount = result.Data.OutstandingCount;
                ReportGrid.ItemsSource = rows;
                TotalOutstandingText.Text = totalOutstanding.ToString("N2");
                CountText.Text = string.Format(UiText.T("عدد الحسابات المستحقة: {0}", "Outstanding accounts: {0}"), outstandingCount);
                ReportGrid.UpdateLayout();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء تحميل التقرير", "An error occurred while loading the report")}: {ex.Message}",
                    UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _loadingService.Hide();
            }
        }

        private void PrintButton_Click(object sender, RoutedEventArgs e)
            => AccountingReportExporter.Show(PreviewAction.Print, BuildReport, this);

        private void ExportExcelButton_Click(object sender, RoutedEventArgs e)
            => AccountingReportExporter.Show(PreviewAction.Excel, BuildReport, this);

        private ReportData BuildReport()
        {
            var rows = (ReportGrid.ItemsSource as IEnumerable<PartyBalanceRowDto>)?.ToList() ?? new List<PartyBalanceRowDto>();
            var isCustomer = _role == UserRole.Customer;
            var report = new ReportData
            {
                Title = _combinedMode
                    ? UiText.T("أرصدة الحسابات", "Accounts balances")
                    : isCustomer ? UiText.T("ذمم العملاء", "Customer balances") : UiText.T("ذمم الموردين", "Supplier payables"),
                FileName = _combinedMode ? "AccountsBalances" : isCustomer ? "CustomerBalances" : "SupplierBalances"
            }
            .AddInfo(UiText.T("حتى تاريخ", "As of date"), AsOfDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddInfo(UiText.T("إجمالي المستحق", "Total outstanding"), TotalOutstandingText.Text)
            .AddInfo(UiText.T("عدد الحسابات", "Account count"), rows.Count.ToString());

            var headers = new List<string>();
            if (_combinedMode)
                headers.Add(UiText.T("نوع الحساب", "Party type"));
            headers.AddRange(new[]
            {
                UiText.T("الاسم", "Name"), UiText.T("الهاتف", "Phone"), UiText.T("إجمالي المدين", "Total debit"),
                UiText.T("إجمالي الدائن", "Total credit"), UiText.T("الرصيد المستحق", "Outstanding balance"),
                UiText.T("آخر حركة", "Last movement")
            });
            var showRole = (RoleFilterComboBox.SelectedValue?.ToString() ?? "all") == "all";
            report.Sections.Add(ReportSection.Create(headers, rows, row =>
            {
                var values = new List<object?>();
                if (_combinedMode)
                    values.Add(showRole ? row.RoleLabel : null);
                values.AddRange(new object?[] { row.Name, row.PhoneNumber, row.TotalDebit, row.TotalCredit, row.Balance, row.LastMovementDate });
                return values.ToArray();
            }));
            return report;
        }

        private void ReportGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (ReportGrid.SelectedItem is PartyBalanceRowDto row)
                WindowManager.ShowDialog<UserStatementWindow>(WindowSizeType.LargeRectangle, window =>
                {
                    if (_combinedMode)
                        window.InitializeCombined(row.UserId);
                    else
                        window.Initialize(row.UserId, _role);
                });
        }

        private void ReportGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ReceivePaymentButton.IsEnabled = ReportGrid.SelectedItem is PartyBalanceRowDto row && (_role == UserRole.Customer ? row.Balance < 0m : row.Balance > 0m);
        }

        private async void ReceivePaymentButton_Click(object sender, RoutedEventArgs e)
        {
            if (ReportGrid.SelectedItem is not PartyBalanceRowDto row || (_role == UserRole.Customer ? row.Balance >= 0m : row.Balance <= 0m))
            {
                MessageBox.Show(_role == UserRole.Customer
                        ? UiText.T("يرجى اختيار عميل لديه رصيد مستحق.", "Please select a customer with an outstanding balance.")
                        : UiText.T("يرجى اختيار مورد لديه رصيد مستحق.", "Please select a supplier with an outstanding balance."),
                    UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (_role == UserRole.Customer)
            {
                WindowManager.ShowDialog<CreateVoucher>(WindowSizeType.MediumRectangle,
                    window => window.InitializeCustomerPayment(row.UserId, -row.Balance));
            }
            else
            {
                WindowManager.ShowDialog<PaymentVoucher>(WindowSizeType.MediumRectangle,
                    window => window.InitializeSupplierPayment(row.UserId, row.Balance));
            }
            await GenerateAsync();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
    }
}
