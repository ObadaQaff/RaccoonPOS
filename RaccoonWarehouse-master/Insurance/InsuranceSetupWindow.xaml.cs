using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Insurance;
using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Insurance;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Invoices;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Insurance;

/// <summary>Contracts, plans, members and coverage rules. Records are chosen by name; their database ids are never shown.</summary>
public partial class InsuranceSetupWindow : Window
{
    private readonly IInsuranceManagementService _service;
    private readonly ILoadingService _loading;
    private readonly IProductService _productService;
    private readonly IStockService _stockService;
    private readonly IUserService _userService;
    private readonly IPermissionService _permissions;
    private readonly ApplicationDbContext _db;

    // The search boxes keep these list objects, so they are refilled, never replaced.
    private readonly List<InsuranceCompanyDto> _companies = new();
    private readonly List<UserReadDto> _customers = new();
    private List<ContractRow> _contracts = new();
    private List<InsurancePlan> _plans = new();

    private InsuranceContractDto? _editedContract;
    private InsurancePlan? _editedPlan;
    private InsuranceMemberPolicyDto? _editedMember;
    private InsuranceCoverageRuleDto? _editedRule;
    private int? _ruleProductId;
    private bool _busy;      // one database call at a time on the shared context
    private bool _filling;   // lists are being filled: ignore selection events

    public sealed record StatusChoice(InsuranceRecordStatus Value, string Label);
    public sealed record PlanChoice(int? Id, string Label);
    public sealed record ContractRow(InsuranceContractDto Contract, string CompanyName)
    {
        public string Title => $"{Contract.ContractNumber} - {Contract.Name} ({CompanyName})";
        public string StatusLabel => StatusText(Contract.Status);
    }
    public sealed record PlanRow(InsurancePlan Plan)
    {
        public string StatusLabel => StatusText(Plan.Status);
    }
    public sealed record MemberRow(InsuranceMemberPolicyDto Member, string CustomerName, string CompanyName, string ContractTitle, string PlanName)
    {
        public string StatusLabel => StatusText(Member.Status);
    }
    public sealed record RuleRow(InsuranceCoverageRuleDto Rule, string ProductName, string PlanName)
    {
        public string AuthorizationText => YesNo(Rule.RequiresAuthorization);
        public string ExcludedText => YesNo(Rule.IsExcluded);
    }

    public InsuranceSetupWindow(IInsuranceManagementService service, ILoadingService loading, IProductService productService,
        IStockService stockService, IUserService userService, IPermissionService permissions, ApplicationDbContext db)
    {
        _service = service;
        _loading = loading;
        _productService = productService;
        _stockService = stockService;
        _userService = userService;
        _permissions = permissions;
        _db = db;

        InitializeComponent();
        var statuses = Enum.GetValues<InsuranceRecordStatus>().Select(x => new StatusChoice(x, StatusText(x))).ToList();
        foreach (var combo in new[] { ContractStatusCombo, PlanStatusCombo, MemberStatusCombo }) combo.ItemsSource = statuses;
        InsuranceUi.Search(ContractCompanyCombo, _companies, x => x.Name);
        InsuranceUi.Search(MemberCustomerCombo, _customers, x => x.Name ?? string.Empty);
        UiText.ApplyWindow(this);
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
    }

    private static string StatusText(InsuranceRecordStatus status) => status switch
    {
        InsuranceRecordStatus.Draft => UiText.T("مسودة", "Draft"),
        InsuranceRecordStatus.Active => UiText.T("فعال", "Active"),
        InsuranceRecordStatus.Inactive => UiText.T("غير فعال", "Inactive"),
        _ => UiText.T("منتهي", "Expired")
    };
    private static string YesNo(bool value) => value ? UiText.T("نعم", "Yes") : UiText.T("لا", "No");

    private ContractRow? SelectedContract => ContractPicker.SelectedItem as ContractRow;

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        _companies.AddRange(Required(await _service.GetCompaniesAsync()));
        var users = await _userService.GetAllAsync();
        _customers.AddRange((users.Data ?? Enumerable.Empty<UserReadDto>()).OrderBy(x => x.Name));
        ResetItems(ContractCompanyCombo, _companies);
        ResetItems(MemberCustomerCombo, _customers);
        await LoadContractsAsync(null);
        await LoadMembersAsync();
        ClearPlan(); ClearMember();
        await LoadRulesAsync();
    });

    // ---------- loading ----------
    private async Task LoadContractsAsync(int? selectId)
    {
        var contracts = Required(await _service.GetContractsAsync());
        _plans = await _db.InsurancePlans.AsNoTracking().OrderBy(x => x.Name).ToListAsync();
        _contracts = contracts.Select(x => new ContractRow(x, CompanyName(x.InsuranceCompanyId))).ToList();
        _filling = true;
        try
        {
            ContractsGrid.ItemsSource = _contracts;
            ContractPicker.ItemsSource = _contracts;
            MemberContractCombo.ItemsSource = _contracts;
            var row = _contracts.FirstOrDefault(x => x.Contract.Id == selectId) ?? _contracts.FirstOrDefault();
            ContractPicker.SelectedItem = row;
            ContractsGrid.SelectedItem = row;
        }
        finally { _filling = false; }
        ShowEmpty(ContractsGrid, ContractsGridEmpty);
        ShowContract(SelectedContract?.Contract);
        ShowPlans();
    }

    private void ShowPlans()
    {
        var contractId = SelectedContract?.Contract.Id;
        PlansGrid.ItemsSource = _plans.Where(x => x.InsuranceContractId == contractId).Select(x => new PlanRow(x)).ToList();
        ShowEmpty(PlansGrid, PlansGridEmpty);
        RulePlanCombo.ItemsSource = PlanChoices(contractId, UiText.T("كل الخطط", "All plans"));
        RulePlanCombo.SelectedIndex = 0;
    }

    private async Task LoadMembersAsync()
    {
        var members = Required(await _service.GetMemberPoliciesAsync());
        var customers = _customers.GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First().Name);
        MembersGrid.ItemsSource = members.Select(x => new MemberRow(x,
            customers.GetValueOrDefault(x.CustomerId) ?? "—", CompanyName(x.InsuranceCompanyId),
            _contracts.FirstOrDefault(c => c.Contract.Id == x.InsuranceContractId)?.Contract.Name ?? "—",
            PlanName(x.InsurancePlanId, "—"))).ToList();
        ShowEmpty(MembersGrid, MembersGridEmpty);
    }

    private async Task LoadRulesAsync()
    {
        var rows = new List<RuleRow>();
        if (await CurrentVersionAsync() is { } version)
        {
            var rules = Required(await _service.GetCoverageRulesAsync(version.Id));
            var productIds = rules.Where(x => x.ProductId.HasValue).Select(x => x.ProductId!.Value).Distinct().ToList();
            var names = await _db.Set<Product>().AsNoTracking().Where(x => productIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name);
            rows = rules.Select(x => new RuleRow(x,
                x.ProductId is int id ? names.GetValueOrDefault(id) ?? "—" : x.ServiceCode ?? "—",
                PlanName(x.InsurancePlanId, UiText.T("كل الخطط", "All plans")))).ToList();
        }
        RulesGrid.ItemsSource = rows;
        ShowEmpty(RulesGrid, RulesGridEmpty);
        ClearRule();
    }

    // Rules hang on a contract version. Users see only the contract; the version in force is picked here.
    private async Task<InsuranceContractVersionDto?> CurrentVersionAsync()
    {
        if (SelectedContract is not { } row) return null;
        var versions = Required(await _service.GetContractVersionsAsync(row.Contract.Id));
        return versions.FirstOrDefault(x => x.IsActive) ?? versions.FirstOrDefault();
    }

    // ---------- selection ----------
    private async void ContractPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        _filling = true;
        ContractsGrid.SelectedItem = SelectedContract;
        _filling = false;
        await ContractChangedAsync();
    }

    private async void ContractsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || ContractsGrid.SelectedItem is not ContractRow row) return;
        _filling = true;
        ContractPicker.SelectedItem = row;
        _filling = false;
        await ContractChangedAsync();
    }

    private async Task ContractChangedAsync()
    {
        ShowContract(SelectedContract?.Contract);
        ShowPlans();
        ClearPlan();
        await RunAsync(LoadRulesAsync);
    }

    private void PlansGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PlansGrid.SelectedItem is not PlanRow { Plan: var plan }) return;
        _editedPlan = plan;
        PlanFormTitle.Text = UiText.T("تعديل الخطة", "Edit plan");
        PlanCodeTextBox.Text = plan.Code;
        PlanNameTextBox.Text = plan.Name;
        PlanFromPicker.SelectedDate = plan.ValidFrom;
        PlanToPicker.SelectedDate = plan.ValidTo;
        SelectStatus(PlanStatusCombo, plan.Status);
    }

    private void MembersGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MembersGrid.SelectedItem is not MemberRow { Member: var member }) return;
        _editedMember = member;
        MemberFormTitle.Text = UiText.T("تعديل العضوية", "Edit membership");
        ResetItems(MemberCustomerCombo, _customers);
        MemberCustomerCombo.SelectedItem = _customers.FirstOrDefault(x => x.Id == member.CustomerId);
        MemberContractCombo.SelectedItem = _contracts.FirstOrDefault(x => x.Contract.Id == member.InsuranceContractId);
        SelectPlan(MemberPlanCombo, member.InsurancePlanId);
        MemberNumberTextBox.Text = member.MemberNumber;
        MemberPolicyTextBox.Text = member.PolicyNumber;
        MemberFromPicker.SelectedDate = member.ValidFrom;
        MemberToPicker.SelectedDate = member.ValidTo;
        SelectStatus(MemberStatusCombo, member.Status);
    }

    private void MemberContractCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var contractId = (MemberContractCombo.SelectedItem as ContractRow)?.Contract.Id;
        MemberPlanCombo.ItemsSource = PlanChoices(contractId, UiText.T("بدون خطة", "No plan"));
        MemberPlanCombo.SelectedIndex = 0;
    }

    private void RulesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RulesGrid.SelectedItem is not RuleRow row) return;
        var rule = row.Rule;
        _editedRule = rule;
        _ruleProductId = rule.ProductId;
        RuleFormTitle.Text = UiText.T("تعديل القاعدة", "Edit rule");
        RuleProductTextBox.Text = row.ProductName;
        SelectPlan(RulePlanCombo, rule.InsurancePlanId);
        RuleCoverageTextBox.Text = Number(rule.CoveragePercent);
        RuleCopayTextBox.Text = Number(rule.CopayPercent);
        RuleDiscountTextBox.Text = Number(rule.DiscountPercent);
        RuleFixedDiscountTextBox.Text = Number(rule.FixedDiscountAmount);
        RuleAuthorizationCheckBox.IsChecked = rule.RequiresAuthorization;
        RuleExcludedCheckBox.IsChecked = rule.IsExcluded;
    }

    // ---------- new ----------
    private void NewContract_Click(object sender, RoutedEventArgs e) { ShowContract(null); ContractNumberTextBox.Focus(); }
    private void NewPlan_Click(object sender, RoutedEventArgs e) { ClearPlan(); PlanCodeTextBox.Focus(); }
    private void NewMember_Click(object sender, RoutedEventArgs e) { ClearMember(); MemberCustomerCombo.Focus(); }
    private void NewRule_Click(object sender, RoutedEventArgs e) => ClearRule();

    private void ShowContract(InsuranceContractDto? contract)
    {
        _editedContract = contract;
        ContractFormTitle.Text = contract == null ? UiText.T("عقد جديد", "New contract") : UiText.T("تعديل العقد", "Edit contract");
        ContractNumberTextBox.Text = contract?.ContractNumber ?? string.Empty;
        ContractNameTextBox.Text = contract?.Name ?? string.Empty;
        ResetItems(ContractCompanyCombo, _companies);
        ContractCompanyCombo.SelectedItem = _companies.FirstOrDefault(x => x.Id == contract?.InsuranceCompanyId);
        ContractFromPicker.SelectedDate = contract?.ValidFrom ?? DateTime.Today;
        ContractToPicker.SelectedDate = contract?.ValidTo ?? DateTime.Today.AddYears(1);
        SelectStatus(ContractStatusCombo, contract?.Status ?? InsuranceRecordStatus.Active);
    }

    private void ClearPlan()
    {
        _editedPlan = null;
        PlansGrid.SelectedItem = null;
        PlanFormTitle.Text = UiText.T("خطة جديدة", "New plan");
        PlanCodeTextBox.Clear(); PlanNameTextBox.Clear();
        PlanFromPicker.SelectedDate = SelectedContract?.Contract.ValidFrom ?? DateTime.Today;
        PlanToPicker.SelectedDate = SelectedContract?.Contract.ValidTo ?? DateTime.Today.AddYears(1);
        SelectStatus(PlanStatusCombo, InsuranceRecordStatus.Active);
    }

    private void ClearMember()
    {
        _editedMember = null;
        MembersGrid.SelectedItem = null;
        MemberFormTitle.Text = UiText.T("عضوية جديدة", "New membership");
        ResetItems(MemberCustomerCombo, _customers);
        MemberContractCombo.SelectedItem = SelectedContract;
        MemberPlanCombo.SelectedIndex = 0;
        MemberNumberTextBox.Clear(); MemberPolicyTextBox.Clear();
        MemberFromPicker.SelectedDate = DateTime.Today;
        MemberToPicker.SelectedDate = SelectedContract?.Contract.ValidTo is { } end && end > DateTime.Today ? end : DateTime.Today.AddYears(1);
        SelectStatus(MemberStatusCombo, InsuranceRecordStatus.Active);
    }

    private void ClearRule()
    {
        _editedRule = null;
        _ruleProductId = null;
        RulesGrid.SelectedItem = null;
        RuleFormTitle.Text = UiText.T("قاعدة جديدة", "New rule");
        RuleProductTextBox.Clear();
        RulePlanCombo.SelectedIndex = 0;
        RuleCoverageTextBox.Clear();
        RuleCopayTextBox.Text = RuleDiscountTextBox.Text = RuleFixedDiscountTextBox.Text = "0";
        RuleAuthorizationCheckBox.IsChecked = RuleExcludedCheckBox.IsChecked = false;
    }

    // ---------- save ----------
    private async void SaveContract_Click(object sender, RoutedEventArgs e)
    {
        if (!CanSave(_editedContract != null)) return;
        if (Blank(ContractNumberTextBox) || Blank(ContractNameTextBox)) { Warn("أدخل رقم العقد واسمه.", "Enter the contract number and name."); return; }
        if (ContractCompanyCombo.SelectedItem is not InsuranceCompanyDto company) { Warn("اختر شركة التأمين من القائمة.", "Choose the insurance company from the list."); return; }
        if (_editedContract is { } edited && edited.InsuranceCompanyId != company.Id
            && MembersGrid.ItemsSource is IEnumerable<MemberRow> members && members.Any(x => x.Member.InsuranceContractId == edited.Id))
        {
            Warn("لا يمكن تغيير شركة عقد له أعضاء. أضف عقدًا جديدًا للشركة الأخرى.", "The company of a contract with members cannot change. Add a new contract for the other company.");
            return;
        }
        if (!TryPeriod(ContractFromPicker, ContractToPicker, out var from, out var to)) return;
        await RunAsync(async () =>
        {
            var saved = Required(await _service.SaveContractAsync(new InsuranceContractWriteDto
            {
                Id = _editedContract?.Id ?? 0, ContractNumber = ContractNumberTextBox.Text.Trim(), Name = ContractNameTextBox.Text.Trim(),
                InsuranceCompanyId = company.Id, ValidFrom = from, ValidTo = to, Status = Status(ContractStatusCombo),
                AdministratorId = _editedContract?.AdministratorId, ContractualPayerId = _editedContract?.ContractualPayerId,
                PaymentDueDays = _editedContract?.PaymentDueDays
            }));
            await LoadContractsAsync(saved.Id);
            await LoadMembersAsync();
            ClearPlan(); ClearMember();
            await LoadRulesAsync();
            Saved();
        });
    }

    private async void SavePlan_Click(object sender, RoutedEventArgs e)
    {
        if (!CanSave(_editedPlan != null)) return;
        if (SelectedContract is not { } contract) { Warn("أضف عقدًا أولًا ثم اختره من أعلى الشاشة.", "Add a contract first, then select it at the top."); return; }
        if (Blank(PlanCodeTextBox) || Blank(PlanNameTextBox)) { Warn("أدخل رمز الخطة واسمها.", "Enter the plan code and name."); return; }
        if (!TryPeriod(PlanFromPicker, PlanToPicker, out var from, out var to)) return;
        await RunAsync(async () =>
        {
            Required(await _service.SavePlanAsync(new InsurancePlanWriteDto
            {
                Id = _editedPlan?.Id ?? 0, InsuranceContractId = contract.Contract.Id,
                InsuranceContractVersionId = _editedPlan?.InsuranceContractVersionId, NameEnglish = _editedPlan?.NameEnglish, Notes = _editedPlan?.Notes,
                Code = PlanCodeTextBox.Text.Trim(), Name = PlanNameTextBox.Text.Trim(), ValidFrom = from, ValidTo = to, Status = Status(PlanStatusCombo)
            }));
            await LoadContractsAsync(contract.Contract.Id);
            await LoadMembersAsync();
            ClearPlan(); ClearMember();
            await LoadRulesAsync();
            Saved();
        });
    }

    private async void SaveMember_Click(object sender, RoutedEventArgs e)
    {
        if (!CanSave(_editedMember != null)) return;
        if (MemberCustomerCombo.SelectedItem is not UserReadDto customer) { Warn("اختر العميل من القائمة.", "Choose the customer from the list."); return; }
        if (MemberContractCombo.SelectedItem is not ContractRow contract) { Warn("اختر العقد.", "Choose the contract."); return; }
        if (Blank(MemberNumberTextBox)) { Warn("أدخل رقم العضوية.", "Enter the member number."); return; }
        if (!TryPeriod(MemberFromPicker, MemberToPicker, out var from, out var to)) return;
        await RunAsync(async () =>
        {
            var id = _editedMember?.Id ?? 0;
            var stored = id > 0 ? await _db.InsuranceMemberPolicies.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) : null;
            Required(await _service.SaveMemberPolicyAsync(new InsuranceMemberPolicyWriteDto
            {
                Id = id, CustomerId = customer.Id, InsuranceContractId = contract.Contract.Id,
                InsuranceCompanyId = contract.Contract.InsuranceCompanyId, InsurancePlanId = (MemberPlanCombo.SelectedItem as PlanChoice)?.Id,
                MemberNumber = MemberNumberTextBox.Text.Trim(), PolicyNumber = Blank(MemberPolicyTextBox) ? null : MemberPolicyTextBox.Text.Trim(),
                ValidFrom = from, ValidTo = to, Status = Status(MemberStatusCombo),
                // Not on this screen: keep what is stored.
                BeneficiaryCategoryId = stored?.BeneficiaryCategoryId, CardNumber = stored?.CardNumber,
                IsPrimary = stored?.IsPrimary ?? false, Notes = stored?.Notes
            }));
            await LoadMembersAsync();
            ClearMember();
            Saved();
        });
    }

    private async void SaveRule_Click(object sender, RoutedEventArgs e)
    {
        if (!CanSave(_editedRule != null)) return;
        if (SelectedContract is not { } contract) { Warn("أضف عقدًا أولًا ثم اختره من أعلى الشاشة.", "Add a contract first, then select it at the top."); return; }
        if (_ruleProductId == null && _editedRule == null) { Warn("اختر الصنف.", "Choose the item."); return; }
        if (!TryNumber(RuleCoverageTextBox, false, out var coverage) || !TryNumber(RuleCopayTextBox, true, out var copay)
            || !TryNumber(RuleDiscountTextBox, true, out var discount) || !TryNumber(RuleFixedDiscountTextBox, true, out var fixedDiscount)
            || coverage > 100m || copay > 100m || discount > 100m)
        {
            Warn("أدخل النسب من 0 إلى 100، والخصم الثابت 0 أو أكثر.", "Enter percentages from 0 to 100 and a fixed discount of 0 or more.");
            return;
        }
        var planId = (RulePlanCombo.SelectedItem as PlanChoice)?.Id;
        if (_ruleProductId != null && RulesGrid.ItemsSource is IEnumerable<RuleRow> rows
            && rows.Any(x => x.Rule.Id != (_editedRule?.Id ?? 0) && x.Rule.ProductId == _ruleProductId && x.Rule.InsurancePlanId == planId))
        {
            Warn("توجد قاعدة لهذا الصنف في نفس الخطة. اخترها من الجدول وعدّلها.", "This item already has a rule in the same plan. Select it in the table and edit it.");
            return;
        }
        await RunAsync(async () =>
        {
            var old = _editedRule;
            var versionId = old?.InsuranceContractVersionId ?? (await CurrentVersionAsync())?.Id
                ?? Required(await _service.SaveContractVersionAsync(new InsuranceContractVersionWriteDto
                {
                    InsuranceContractId = contract.Contract.Id, VersionNumber = 1, IsActive = true,
                    ValidFrom = contract.Contract.ValidFrom, ValidTo = contract.Contract.ValidTo
                })).Id;
            Required(await _service.SaveCoverageRuleAsync(new InsuranceCoverageRuleWriteDto
            {
                Id = old?.Id ?? 0, InsuranceContractVersionId = versionId, InsurancePlanId = planId, ProductId = _ruleProductId,
                CoveragePercent = coverage, CopayPercent = copay, DiscountPercent = discount, FixedDiscountAmount = fixedDiscount,
                RequiresAuthorization = RuleAuthorizationCheckBox.IsChecked == true, IsExcluded = RuleExcludedCheckBox.IsChecked == true,
                ValidFrom = old?.ValidFrom ?? contract.Contract.ValidFrom, ValidTo = old?.ValidTo ?? contract.Contract.ValidTo,
                CategoryId = old?.CategoryId, ServiceCode = old?.ServiceCode, DeductibleAmount = old?.DeductibleAmount ?? 0m,
                PerClaimLimit = old?.PerClaimLimit, AnnualLimit = old?.AnnualLimit, Notes = old?.Notes
            }));
            await LoadRulesAsync();
            Saved();
        });
    }

    private void SelectRuleProduct_Click(object sender, RoutedEventArgs e)
    {
        var search = new ProductSearchWindow(_productService, _stockService, _userService) { Owner = this };
        if (search.ShowDialog() != true || search.SelectedProduct == null) return;
        _ruleProductId = search.SelectedProduct.Id;
        RuleProductTextBox.Text = search.SelectedProduct.Name;
    }

    // ---------- helpers ----------
    private async Task RunAsync(Func<Task> work)
    {
        if (_busy) return;
        _busy = true;
        IsEnabled = false;   // the forms are read while saving, so nothing may change meanwhile
        _loading.Show();
        string? error = null;
        try { await work(); }
        catch (Exception ex) { error = Arabic(ex.Message); }
        finally
        {
            _loading.Hide();
            IsEnabled = true;
            _busy = false;
        }
        if (error != null) MessageBox.Show(this, error, UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        else if (_saved) MessageBox.Show(this, UiText.T("تم الحفظ.", "Saved."), UiText.T("تم", "Success"));
        _saved = false;
    }
    private bool _saved;
    private void Saved() => _saved = true;

    private static T Required<T>(RaccoonWarehouse.Core.Common.Result<T> result) where T : class =>
        result.Success && result.Data != null ? result.Data : throw new InvalidOperationException(result.Message);

    private static string Arabic(string message) => message switch
    {
        "Contract number already exists." => UiText.T("رقم العقد مستخدم في عقد آخر.", message),
        "Insurance plan code already exists in this contract." => UiText.T("رمز الخطة مستخدم في هذا العقد.", message),
        "Member number already exists for this company." => UiText.T("رقم العضوية مستخدم في نفس الشركة.", message),
        _ => message
    };

    private bool CanSave(bool editing)
    {
        if (_permissions.Can("Insurance.Management", editing ? PermissionOperation.Edit : PermissionOperation.Create)) return true;
        Warn("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation.");
        return false;
    }

    private void Warn(string ar, string en) =>
        MessageBox.Show(this, UiText.T(ar, en), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);

    private bool TryPeriod(DatePicker fromPicker, DatePicker toPicker, out DateTime from, out DateTime to)
    {
        from = fromPicker.SelectedDate?.Date ?? default;
        to = toPicker.SelectedDate?.Date ?? default;
        if (fromPicker.SelectedDate != null && toPicker.SelectedDate != null && to >= from) return true;
        Warn("اختر فترة صحيحة.", "Select a valid date range.");
        return false;
    }

    private static bool TryNumber(TextBox box, bool blankIsZero, out decimal value)
    {
        value = 0m;
        if (Blank(box)) return blankIsZero;
        return decimal.TryParse(box.Text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && value >= 0m;
    }

    private static bool Blank(TextBox box) => string.IsNullOrWhiteSpace(box.Text);
    private static string Number(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    private static InsuranceRecordStatus Status(ComboBox combo) => (combo.SelectedItem as StatusChoice)?.Value ?? InsuranceRecordStatus.Active;
    private static void SelectStatus(ComboBox combo, InsuranceRecordStatus status) =>
        combo.SelectedItem = combo.Items.OfType<StatusChoice>().FirstOrDefault(x => x.Value == status);
    private static void SelectPlan(ComboBox combo, int? planId) =>
        combo.SelectedItem = combo.Items.OfType<PlanChoice>().FirstOrDefault(x => x.Id == planId) ?? combo.Items.OfType<PlanChoice>().FirstOrDefault();
    private static void ShowEmpty(DataGrid grid, TextBlock text) => text.Visibility = grid.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    // Shows the whole list again after a search narrowed it, with nothing selected.
    private static void ResetItems<T>(ComboBox combo, List<T> items)
    {
        combo.SelectedItem = null;
        combo.ItemsSource = null;
        combo.ItemsSource = items;
        combo.Text = string.Empty;
    }

    private string CompanyName(int id) => _companies.FirstOrDefault(x => x.Id == id)?.Name ?? "—";
    private string PlanName(int? id, string none) => id is int planId ? _plans.FirstOrDefault(x => x.Id == planId)?.Name ?? "—" : none;
    private List<PlanChoice> PlanChoices(int? contractId, string none) => new[] { new PlanChoice(null, none) }
        .Concat(_plans.Where(x => x.InsuranceContractId == contractId).Select(x => new PlanChoice(x.Id, $"{x.Code} - {x.Name}"))).ToList();
}
