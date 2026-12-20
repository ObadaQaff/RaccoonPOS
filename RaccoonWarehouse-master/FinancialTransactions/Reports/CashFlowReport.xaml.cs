using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Reports.Financial.Dtos;
using RaccoonWarehouse.Domain.Reports.Financial.Filters;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using ClosedXML.Excel;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RaccoonWarehouse.Helpers.Printing;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.FinancialTransactions.Reports
{
    public partial class CashFlowReport : Window
    {
        private readonly IFinancialTransactionService _service;
        private readonly ILoadingService _loadingService;
        private readonly SourceDocumentNavigationService _sourceDocumentNavigationService;
        private readonly IUserService _userService;
        private List<CashFlowRowDto> _currentRows = new();

        public CashFlowReport(
            IFinancialTransactionService service,
            ILoadingService loadingService,
            SourceDocumentNavigationService sourceDocumentNavigationService,
            IUserService userService)
        {

            InitializeComponent();
            _service = service;
            _loadingService = loadingService;
            _sourceDocumentNavigationService = sourceDocumentNavigationService;
            _userService = userService;
            UiText.ApplyWindow(this);

            Loaded += CashFlowReport_Loaded;
        }

        private async void CashFlowReport_Loaded(object sender, RoutedEventArgs e)
        {
            FromDatePicker.SelectedDate = DateTime.Today;
            ToDatePicker.SelectedDate = DateTime.Today;
            IncludeVoidedCheckBox.Visibility = Visibility.Collapsed;

            // Direction
            DirectionComboBox.Items.Clear();
            DirectionComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("الكل", "All"), Tag = null });
            DirectionComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("داخل (قبض)", "In (Receipt)"), Tag = TransactionDirection.In });
            DirectionComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("خارج (صرف)", "Out (Payment)"), Tag = TransactionDirection.Out });
            DirectionComboBox.SelectedIndex = 0;

            // PaymentMethod
            PaymentMethodComboBox.Items.Clear();
            PaymentMethodComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("الكل", "All"), Tag = null });
            foreach (var v in Enum.GetValues(typeof(PaymentMethod)).Cast<PaymentMethod>())
                PaymentMethodComboBox.Items.Add(new ComboBoxItem { Content = v.ToString(), Tag = v });
            PaymentMethodComboBox.SelectedIndex = 0;

            // Voucher type only: this report intentionally excludes invoices and stock documents.
            SourceTypeComboBox.Items.Clear();
            SourceTypeComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("الكل", "All"), Tag = null });
            SourceTypeComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("سند قبض", "Receipt voucher"), Tag = FinancialSourceType.ReceiptVoucher });
            SourceTypeComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("سند صرف", "Payment voucher"), Tag = FinancialSourceType.PaymentVoucher });
            SourceTypeComboBox.SelectedIndex = 0;

            var users = (await _userService.GetAllAsync()).Data?.OrderBy(x => x.Name).ToList() ?? new();
            users.Insert(0, new RaccoonWarehouse.Domain.Users.DTOs.UserReadDto
            {
                Id = 0,
                Name = UiText.T("الكل", "All users")
            });
            SupplierComboBoxSearch.SetItems(UserComboBox, users);
            UserComboBox.SelectedIndex = 0;
        }

        private async void GenerateReportBtn_Click(object sender, RoutedEventArgs e)
        {
            var loadingShown = false;
            try
            {
                if (FromDatePicker.SelectedDate == null || ToDatePicker.SelectedDate == null)
                {
                    MessageBox.Show(UiText.T("يرجى اختيار تاريخ البداية والنهاية.", "Please choose the start and end dates."));
                    return;
                }

                _loadingService.Show();
                loadingShown = true;

                var filter = new CashFlowFilterDto
                {
                    From = FromDatePicker.SelectedDate.Value.Date,
                    To = ToDatePicker.SelectedDate.Value.Date,
                    IncludeVoided = IncludeVoidedCheckBox.IsChecked == true
                };

                if (DirectionComboBox.SelectedItem is ComboBoxItem d && d.Tag is TransactionDirection dir)
                    filter.Direction = dir;

                if (PaymentMethodComboBox.SelectedItem is ComboBoxItem pm && pm.Tag is PaymentMethod method)
                    filter.Method = method;

                if (SourceTypeComboBox.SelectedItem is ComboBoxItem st && st.Tag is FinancialSourceType src)
                    filter.SourceType = src;

                if (UserComboBox.SelectedValue is int userId && userId > 0)
                    filter.UserId = userId;

                var (summary, rows) = await _service.GetVoucherPaymentsReceiptsAsync(filter);

                _currentRows = rows ?? new List<CashFlowRowDto>();
                CashFlowGrid.ItemsSource = _currentRows;

                TotalInText.Text = summary.TotalIn.ToString("0.00");
                TotalOutText.Text = summary.TotalOut.ToString("0.00");
                NetText.Text = summary.Net.ToString("0.00");
                CountText.Text = summary.CountAll.ToString();
                CashNetText.Text = summary.CashNet.ToString("0.00");
                VisaNetText.Text = summary.VisaNet.ToString("0.00");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("خطأ", "Error")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
            finally
            {
                if (loadingShown)
                    _loadingService.Hide();
            }
        }

        private async void CashFlowGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (CashFlowGrid.SelectedItem is not CashFlowRowDto row || row.SourceId is not > 0)
                return;

            try
            {
                _loadingService.Show();
                await _sourceDocumentNavigationService.OpenSourceDocument(
                    row.SourceType.ToString() switch
                    {
                        nameof(FinancialSourceType.ReceiptVoucher) => "Voucher",
                        nameof(FinancialSourceType.PaymentVoucher) => "Voucher",
                        _ => null
                    },
                    row.SourceId);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("خطأ", "Error")}: {ex.Message}",
                    UiText.T("خطأ", "Error"));
            }
            finally
            {
                _loadingService.Hide();
            }
        }

        private void ExportExcelBtn_Click(object sender, RoutedEventArgs e)
            => AccountingReportExporter.Show(PreviewAction.Excel, BuildReport, this);

        private ReportData BuildReport()
        {
            var report = new ReportData { Title = UiText.T("المدفوعات والمقبوضات", "Payments and Receipts"), FileName = "Payments-Receipts" }
                .AddInfo(UiText.T("من تاريخ", "From date"), FromDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo(UiText.T("إلى تاريخ", "To date"), ToDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo(UiText.T("الاتجاه", "Direction"), DirectionComboBox.Text)
                .AddInfo(UiText.T("طريقة الدفع", "Payment method"), PaymentMethodComboBox.Text)
                .AddInfo(UiText.T("المصدر", "Source"), SourceTypeComboBox.Text)
                .AddInfo(UiText.T("المستخدم", "User"), UserComboBox.Text)
                .AddInfo(UiText.T("إجمالي الداخل", "Total in"), TotalInText.Text)
                .AddInfo(UiText.T("إجمالي الخارج", "Total out"), TotalOutText.Text)
                .AddInfo(UiText.T("الصافي", "Net"), NetText.Text)
                .AddInfo(UiText.T("صافي النقد", "Cash net"), CashNetText.Text)
                .AddInfo(UiText.T("صافي الفيزا", "Visa net"), VisaNetText.Text)
                .AddInfo(UiText.T("عدد الحركات", "Transactions"), CountText.Text);
            var headers = new[]
            {
                UiText.T("التاريخ", "Date"), UiText.T("الاتجاه", "Direction"),
                UiText.T("طريقة الدفع", "Payment method"), UiText.T("داخل", "In"),
                UiText.T("خارج", "Out"), UiText.T("الصافي", "Net"),
                UiText.T("المصدر", "Source"), UiText.T("رقم السند", "Voucher number"),
                UiText.T("المستخدم", "User"), UiText.T("الصيدلي", "Pharmacist"),
                UiText.T("الحالة", "Status"), UiText.T("ملاحظات", "Notes")
            };
            report.Sections.Add(ReportSection.Create(headers, _currentRows, row => new object?[]
            {
                row.Date, row.Direction.ToString(), row.Method.ToString(), row.AmountIn, row.AmountOut, row.Net,
                row.SourceType.ToString(), row.DocumentNumber, row.UserName, row.CashierName, row.StatusText, row.Notes
            }));
            return report;
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e) => Close();
    }
}
