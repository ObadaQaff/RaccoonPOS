using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Warehouses;
using RaccoonWarehouse.Domain.CostCenters.DTOs;
using System.Collections.Generic;
using System.Linq;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Warehouses.DTOs;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Threading.Tasks;
using System.Windows;

namespace RaccoonWarehouse.Warehouses
{
    public partial class CreateWarehouse : Window
    {
        private readonly IWarehouseService _warehouseService;
        private bool _isEditMode;
        private int _editingWarehouseId;
        private readonly ICostCenterService _costCenterService;
        private int? _savedCostCenterId;
        private bool _costCentersLoaded;

        private sealed record CostCenterOption(int Id, string Label);

        private const string PermissionArea = "Inventory.Warehouses";
        private readonly IPermissionService _permissions;

        public CreateWarehouse(IWarehouseService warehouseService, IPermissionService permissions, ICostCenterService costCenterService)
        {
            _permissions = permissions;
            _warehouseService = warehouseService;
            _costCenterService = costCenterService;
            Loaded += async (_, _) => await LoadCostCentersAsync();

            InitializeComponent();
            UiText.ApplyWindow(this);
            WarehouseStatus.ItemsSource = Enum.GetValues(typeof(WarehouseStatus));
            UiText.ApplyTranslations(this);
            if (!_permissions.Can(PermissionArea, PermissionOperation.Create)) CreateWarehouseBtn.Visibility = Visibility.Collapsed;
        }

        public void InitializeForEdit(WarehouseWriteDto warehouse)
        {
            if (warehouse == null)
                throw new ArgumentNullException(nameof(warehouse));

            _isEditMode = true;
            _editingWarehouseId = warehouse.Id;

            Title = UiText.T("تعديل مستودع", "Edit Warehouse");
            CreateWarehouseBtn.Content = UiText.T("تحديث", "Update");
            CreateWarehouseBtn.Visibility = _permissions.Can(PermissionArea, PermissionOperation.Edit) ? Visibility.Visible : Visibility.Collapsed;

            WarehouseName.Text = warehouse.Name;
            WarehouseLocation.Text = warehouse.Location;
            WarehousePhone.Text = warehouse.PhoneNumber?.ToString();
            WarehouseDescription.Text = warehouse.Description;
            WarehouseStatus.SelectedItem = warehouse.Status;
            _savedCostCenterId = warehouse.CostCenterId;
        }

        private async Task LoadCostCentersAsync()
        {
            var options = new List<CostCenterOption> { new(0, UiText.T("— بدون —", "— None —")) };
            try
            {
                var tree = await _costCenterService.GetTreeAsync();
                void Add(IEnumerable<CostCenterNodeDto> nodes, int depth)
                {
                    foreach (var node in nodes.Where(x => x.IsActive))
                    {
                        options.Add(new CostCenterOption(node.Id, new string(' ', depth * 3) + $"{node.Code} - {node.Name}"));
                        Add(node.Children, depth + 1);
                    }
                }

                Add(tree, 0);
                _costCentersLoaded = true;
            }
            catch (Exception)
            {
                // The warehouse can still be saved; its saved center is kept as it is.
            }

            CostCenterComboBox.ItemsSource = options;
            CostCenterComboBox.SelectedValue = options.Any(x => x.Id == (_savedCostCenterId ?? 0)) ? _savedCostCenterId ?? 0 : 0;
        }

        // Until the list is loaded, a save keeps the center that is already on the warehouse.
        private int? SelectedCostCenterId()
        {
            if (!_costCentersLoaded)
                return _savedCostCenterId;
            return CostCenterComboBox.SelectedValue is int id && id > 0 ? id : null;
        }

        private bool EnsureAllowed(PermissionOperation operation)
        {
            if (_permissions.Can(PermissionArea, operation)) return true;
            MessageBox.Show(
                UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."),
                UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private async void CreateWarehouseBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureAllowed(_isEditMode ? PermissionOperation.Edit : PermissionOperation.Create)) return;
            try
            {
                var dto = new WarehouseWriteDto
                {
                    Id = _isEditMode ? _editingWarehouseId : 0,
                    Name = WarehouseName.Text,
                    Location = WarehouseLocation.Text,
                    PhoneNumber = int.TryParse(WarehousePhone.Text, out var phone) ? phone : 0,
                    Description = WarehouseDescription.Text,
                    Status = (WarehouseStatus)WarehouseStatus.SelectedValue,
                    CostCenterId = SelectedCostCenterId(),
                    CreatedDate = DateTime.UtcNow,
                    UpdatedDate = DateTime.UtcNow
                };

                var result = _isEditMode
                    ? await _warehouseService.UpdateAsync(dto)
                    : await _warehouseService.CreateAsync(dto);
                if (result.Success)
                {
                    AccountingService.ResetWarehouseCostCenterCache();
                    MessageBox.Show(
                        _isEditMode
                            ? UiText.T("تم تحديث المستودع بنجاح.", "The warehouse was updated successfully.")
                            : UiText.T("تمت إضافة المستودع بنجاح.", "The warehouse was added successfully."),
                        UiText.T("نجاح", "Success"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(
                        result.Message ?? (_isEditMode
                            ? UiText.T("حدث خطأ أثناء تحديث المستودع.", "An error occurred while updating the warehouse.")
                            : UiText.T("حدث خطأ أثناء إضافة المستودع.", "An error occurred while adding the warehouse.")),
                        UiText.T("خطأ", "Error"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }

                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("حدث خطأ", "An error occurred")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void ClearForm()
        {
            WarehouseName.Text = string.Empty;
            WarehouseLocation.Text = string.Empty;
            WarehousePhone.Text = string.Empty;
            WarehouseDescription.Text = string.Empty;
            WarehouseStatus.SelectedIndex = -1;
        }
    }
}
