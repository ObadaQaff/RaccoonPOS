using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Common.Loading;
using IPermissionService = RaccoonWarehouse.Core.Permissions.IPermissionService;
using PermissionOperation = RaccoonWarehouse.Domain.Enums.PermissionOperation;
using RaccoonWarehouse.Domain.CostCenters.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Accounting;

public partial class CostCentersWindow : Window
{
    private sealed record ParentItem(int? Id, string Label);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILoadingService _loadingService;
    private readonly IPermissionService _permissions;
    private List<CostCenterNodeDto> _tree = new();
    private List<CostCenterNodeDto> _flat = new();
    private int? _editingId;
    private bool _suppressParentChange;

    public CostCentersWindow(IServiceScopeFactory scopeFactory, ILoadingService loadingService, IPermissionService permissions)
    {
        _permissions = permissions;
        _scopeFactory = scopeFactory;
        _loadingService = loadingService;

        InitializeComponent();
        UiText.ApplyWindow(this);
        Loaded += async (_, _) => await LoadAsync(null);
    }

    private async Task LoadAsync(int? selectId)
    {
        try
        {
            _loadingService.Show();
            using var scope = _scopeFactory.CreateScope();
            _tree = await scope.ServiceProvider.GetRequiredService<ICostCenterService>().GetTreeAsync();
            _flat = Flatten(_tree).ToList();
            BindTree();
            _loadingService.Hide();
        }
        catch (Exception ex)
        {
            _loadingService.Hide();
            MessageBox.Show(this, $"تعذر تحميل مراكز التكلفة.\n{ex.Message}", "مراكز التكلفة", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var selected = selectId.HasValue ? _flat.FirstOrDefault(x => x.Id == selectId.Value) : null;
        if (selected != null)
            ShowDetails(selected);
        else
            await StartNewAsync(null);
    }

    private void BindTree()
    {
        var showInactive = ShowInactiveCheckBox.IsChecked == true;
        CostCenterTree.ItemsSource = showInactive ? _tree : ActiveOnly(_tree);
        var active = _flat.Count(x => x.IsActive);
        CountText.Text = $"عدد المراكز: {_flat.Count}   |   النشطة: {active}";
    }

    private void FillParents(int? excludeId)
    {
        // A center cannot move under itself or one of its sub-centers.
        var excluded = new HashSet<int>();
        if (excludeId.HasValue && _flat.FirstOrDefault(x => x.Id == excludeId.Value) is { } self)
            foreach (var node in Flatten(new[] { self }))
                excluded.Add(node.Id);

        var items = new List<ParentItem> { new(null, "— بدون (مركز رئيسي) —") };
        items.AddRange(_flat
            .Where(x => x.IsActive && !excluded.Contains(x.Id))
            .Select(x => new ParentItem(x.Id, $"{x.Code} - {x.Name}")));
        _suppressParentChange = true;
        ParentComboBox.ItemsSource = items;
        _suppressParentChange = false;
    }

    private void SelectParent(int? parentId)
    {
        _suppressParentChange = true;
        ParentComboBox.SelectedItem = (ParentComboBox.ItemsSource as IEnumerable<ParentItem>)?
            .FirstOrDefault(x => x.Id == parentId)
            ?? (ParentComboBox.ItemsSource as IEnumerable<ParentItem>)?.FirstOrDefault();
        _suppressParentChange = false;
    }

    private void ShowDetails(CostCenterNodeDto node)
    {
        _editingId = node.Id;
        FillParents(node.Id);
        SelectParent(node.ParentId);
        CodeTextBox.Text = node.Code;
        NameTextBox.Text = node.Name;
        ActiveCheckBox.IsChecked = node.IsActive;
        ActiveCheckBox.IsEnabled = true;
        ModeText.Text = $"تعديل: {node.Code} - {node.Name}";
    }

    private async Task StartNewAsync(int? parentId)
    {
        _editingId = null;
        FillParents(null);
        SelectParent(parentId);
        NameTextBox.Text = string.Empty;
        ActiveCheckBox.IsChecked = true;
        ActiveCheckBox.IsEnabled = false;
        ModeText.Text = parentId.HasValue ? "مركز فرعي جديد" : "مركز رئيسي جديد";
        CodeTextBox.Text = await SuggestCodeAsync(parentId);
        NameTextBox.Focus();
    }

    private async Task<string> SuggestCodeAsync(int? parentId)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ICostCenterService>().SuggestCodeAsync(parentId);
        }
        catch
        {
            return string.Empty;
        }
    }

    private async void ParentComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // For a new center, keep the suggested code in step with the chosen parent.
        if (_suppressParentChange || _editingId.HasValue || ParentComboBox.SelectedItem is not ParentItem parent)
            return;
        CodeTextBox.Text = await SuggestCodeAsync(parent.Id);
        ModeText.Text = parent.Id.HasValue ? "مركز فرعي جديد" : "مركز رئيسي جديد";
    }

    private void CostCenterTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is CostCenterNodeDto node)
        {
            StatusText.Text = string.Empty;
            ShowDetails(_flat.FirstOrDefault(x => x.Id == node.Id) ?? node);
        }
    }

    private const string ChartArea = "Accounting.ChartOfAccounts";

    private bool IsDenied(PermissionOperation operation)
    {
        if (_permissions.Can(ChartArea, operation)) return false;
        MessageBox.Show(UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
        return true;
    }

    private async void NewRootBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Create)) return;
        StatusText.Text = string.Empty;
        await StartNewAsync(null);
    }

    private async void NewChildBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(PermissionOperation.Create)) return;
        StatusText.Text = string.Empty;
        if (CostCenterTree.SelectedItem is not CostCenterNodeDto selected)
        {
            MessageBox.Show(this, "اختر المركز الرئيسي من الشجرة أولاً.", "مراكز التكلفة", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!selected.IsActive)
        {
            MessageBox.Show(this, "لا يمكن الإضافة تحت مركز موقوف.", "مراكز التكلفة", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await StartNewAsync(selected.Id);
    }

    private async void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsDenied(_editingId.HasValue ? PermissionOperation.Edit : PermissionOperation.Create)) return;
        var code = CodeTextBox.Text?.Trim() ?? string.Empty;
        var name = NameTextBox.Text?.Trim() ?? string.Empty;
        var parentId = (ParentComboBox.SelectedItem as ParentItem)?.Id;
        if (code.Length == 0 || name.Length == 0)
        {
            MessageBox.Show(this, "أدخل الرمز والاسم.", "مراكز التكلفة", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int savedId;
        try
        {
            _loadingService.Show();
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<ICostCenterService>();
            if (_editingId is int id)
            {
                await service.UpdateAsync(id, code, name, parentId, ActiveCheckBox.IsChecked == true);
                savedId = id;
            }
            else
            {
                savedId = (await service.CreateAsync(code, name, parentId)).Id;
            }
            _loadingService.Hide();
        }
        catch (Exception ex)
        {
            _loadingService.Hide();
            MessageBox.Show(this, $"تعذر الحفظ.\n{ex.Message}", "مراكز التكلفة", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        await LoadAsync(savedId);
        StatusText.Text = $"تم الحفظ ({DateTime.Now:hh:mm tt}).";
    }

    private void ShowInactiveCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            BindTree();
    }

    private void BackBtn_Click(object sender, RoutedEventArgs e) => Close();

    private static IEnumerable<CostCenterNodeDto> Flatten(IEnumerable<CostCenterNodeDto> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Flatten(node.Children))
                yield return child;
        }
    }

    private static List<CostCenterNodeDto> ActiveOnly(IEnumerable<CostCenterNodeDto> nodes) => nodes
        .Where(x => x.IsActive)
        .Select(x => new CostCenterNodeDto
        {
            Id = x.Id,
            Code = x.Code,
            Name = x.Name,
            ParentId = x.ParentId,
            IsActive = x.IsActive,
            Children = ActiveOnly(x.Children)
        })
        .ToList();
}
