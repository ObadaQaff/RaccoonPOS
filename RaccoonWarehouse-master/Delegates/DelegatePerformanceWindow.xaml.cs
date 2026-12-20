using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Domain.Delegates;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using RaccoonWarehouse.Helpers;
namespace RaccoonWarehouse.Delegates
{
    public sealed record DelegateBasisItem(DelegateCommissionBasis Id, string Name)
    {
        public override string ToString() => Name;
    }

    public partial class DelegatePerformanceWindow : Window
    {
        private readonly IDelegatePerformanceService _performance;
        private readonly ObservableCollection<DelegateCommissionRuleRow> _rules = new();
        private List<DelegateTargetRow> _targets = new();
        private int _targetYear, _targetMonth;
        private int _planId;

        public DelegatePerformanceWindow(IDelegatePerformanceService performance)
        {
            _performance = performance;
            InitializeComponent();
            UiText.ApplyWindow(this);

            var today = DateTime.Today;
            FromDate.SelectedDate = new DateTime(today.Year, today.Month, 1);
            ToDate.SelectedDate = today;
            YearBox.Text = today.Year.ToString();
            MonthCombo.ItemsSource = Enumerable.Range(1, 12).ToList();
            MonthCombo.SelectedItem = today.Month;
            BasisColumn.ItemsSource = new List<DelegateBasisItem>
            {
                new(DelegateCommissionBasis.NetSales, "صافي المبيعات"),
                new(DelegateCommissionBasis.Collections, "التحصيل")
            };
            RulesGrid.ItemsSource = _rules;
            Loaded += Window_Loaded;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            await LoadPerformanceAsync();
            await LoadTargetsAsync();
            await LoadPlansAsync(null);
        });

        // ---------- performance ----------
        private async Task LoadPerformanceAsync()
        {
            var from = FromDate.SelectedDate ?? DateTime.Today;
            var to = ToDate.SelectedDate ?? DateTime.Today;
            if (to < from) { MessageBox.Show("تاريخ النهاية قبل تاريخ البداية."); return; }
            var rows = await BusyGuard.RunAsync(this, () => _performance.GetPerformanceAsync(from, to));
            PerformanceGrid.ItemsSource = rows;
            PerformanceSummary.Text = $"صافي المبيعات: {rows.Sum(r => r.NetSales):0.000}  —  التحصيل: {rows.Sum(r => r.Collections):0.000}  —  "
                + $"إجمالي العمولات: {rows.Sum(r => r.Commission):0.000}.  العمولة محسوبة للعرض فقط ولا تُرحّل محاسبياً.";
        }

        private async void ShowPerformance_Click(object sender, RoutedEventArgs e) => await SafeAsync(LoadPerformanceAsync);

        // ---------- targets ----------
        private bool TryReadPeriod(out int year, out int month)
        {
            month = MonthCombo.SelectedItem is int m ? m : 0;
            if (!int.TryParse(YearBox.Text.Trim(), out year) || year is < 2000 or > 2100 || month == 0)
            {
                MessageBox.Show("أدخل سنة وشهراً صحيحين.");
                return false;
            }
            return true;
        }

        private async Task LoadTargetsAsync()
        {
            if (!TryReadPeriod(out var year, out var month)) return;
            _targets = await BusyGuard.RunAsync(this, () => _performance.GetTargetsAsync(year, month));
            _targetYear = year;
            _targetMonth = month;
            TargetsGrid.ItemsSource = _targets;
        }

        private async void ShowTargets_Click(object sender, RoutedEventArgs e) => await SafeAsync(LoadTargetsAsync);

        private async void SaveTargets_Click(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            if (!TargetsGrid.CommitEdit(DataGridEditingUnit.Row, true)) { MessageBox.Show("صحّح القيمة المدخلة أولاً."); return; }
            if (_targetYear == 0) return;
            // Saved for the period the grid was loaded for, not whatever the boxes show now.
            var result = await BusyGuard.RunAsync(this, () => _performance.SaveTargetsAsync(_targetYear, _targetMonth, _targets));
            MessageBox.Show(result.Message ?? (result.Success ? $"تم حفظ أهداف {_targetMonth}/{_targetYear}." : "تعذر الحفظ."));
        });

        // ---------- commission plans ----------
        private async Task LoadPlansAsync(int? selectId)
        {
            var plans = await BusyGuard.RunAsync(this, () => _performance.GetPlansAsync());
            PlansGrid.ItemsSource = plans;
            var selected = selectId is int id ? plans.FirstOrDefault(p => p.Id == id) : null;
            PlansGrid.SelectedItem = selected;
            if (selected == null) ClearPlanForm();
        }

        private void ClearPlanForm()
        {
            _planId = 0;
            PlanFormTitle.Text = "خطة جديدة";
            PlanNameBox.Text = string.Empty;
            PlanNotesBox.Text = string.Empty;
            PlanActiveCheck.IsChecked = true;
            _rules.Clear();
        }

        private void PlansGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PlansGrid.SelectedItem is not DelegateCommissionPlanRow plan) return;
            _planId = plan.Id;
            PlanFormTitle.Text = "تعديل خطة";
            PlanNameBox.Text = plan.Name;
            PlanNotesBox.Text = plan.Notes ?? string.Empty;
            PlanActiveCheck.IsChecked = plan.IsActive;
            _rules.Clear();
            foreach (var r in plan.Rules)
                _rules.Add(new DelegateCommissionRuleRow { Basis = r.Basis, RatePercent = r.RatePercent, MinAmount = r.MinAmount });
        }

        private void NewPlan_Click(object sender, RoutedEventArgs e)
        {
            PlansGrid.SelectedItem = null;
            ClearPlanForm();
        }

        private void AddRule_Click(object sender, RoutedEventArgs e)
        {
            RulesGrid.CommitEdit(DataGridEditingUnit.Row, true);
            _rules.Add(new DelegateCommissionRuleRow { Basis = DelegateCommissionBasis.NetSales, RatePercent = 1m });
        }

        private void RemoveRule_Click(object sender, RoutedEventArgs e)
        {
            RulesGrid.CommitEdit(DataGridEditingUnit.Row, true);
            if (RulesGrid.SelectedItem is DelegateCommissionRuleRow rule) _rules.Remove(rule);
        }

        private async void SavePlan_Click(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            if (!RulesGrid.CommitEdit(DataGridEditingUnit.Row, true)) { MessageBox.Show("صحّح القيمة المدخلة أولاً."); return; }
            var result = await BusyGuard.RunAsync(this, () => _performance.SavePlanAsync(new DelegateCommissionPlanRow
            {
                Id = _planId,
                Name = PlanNameBox.Text,
                Notes = PlanNotesBox.Text,
                IsActive = PlanActiveCheck.IsChecked == true,
                Rules = _rules.ToList()
            }));
            MessageBox.Show(result.Message ?? (result.Success ? "تم الحفظ." : "تعذر الحفظ."));
            if (result.Success) await LoadPlansAsync(result.Data);
        });

        private async void DeletePlan_Click(object sender, RoutedEventArgs e) => await SafeAsync(async () =>
        {
            if (_planId == 0) { MessageBox.Show("اختر خطة محفوظة أولاً."); return; }
            if (MessageBox.Show($"حذف خطة العمولة «{PlanNameBox.Text}»؟", "تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            var result = await BusyGuard.RunAsync(this, () => _performance.DeletePlanAsync(_planId));
            MessageBox.Show(result.Message ?? string.Empty);
            if (result.Success) await LoadPlansAsync(null);
        });

        private static async Task SafeAsync(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex) { MessageBox.Show(UiText.T("حدث خطأ: ", "Error: ") + ex.Message); }
        }
    }
}
