using Microsoft.Win32;
using RaccoonWarehouse;
using RaccoonWarehouse.Application.Service.Brands;
using RaccoonWarehouse.Application.Service.Categories;
using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.ProductUnits;
using RaccoonWarehouse.Application.Service.SubCategories;
using RaccoonWarehouse.Application.Service.Units;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Common;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Units;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Categories.DTOs;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.ProductUnits.DTOs;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace RaccoonWarehouse.Products
{
    public partial class CreateProduct : Window
    {
        private readonly IProductService _productService;
        private readonly ICategoryService _categoryService;
        private readonly ISubCategoryService _subCategoryService;
        private readonly IBrandService _brandService;
        private readonly IProductUnitService _productUnitService;
        private readonly List<ProductUnitWriteDto> _productUnits = new();
        private readonly IUnitService _unitService;
        private readonly IUserService _userService;
        private bool _isLoaded;
        private int? _preferredSubCategoryId;
        private List<UnitLookupItem> _unitLookupItems = new();
        private bool _isFilteringUnits;
        private bool _isNavigatingUnits;
        private string _unitSearchText = string.Empty;
        private List<RaccoonWarehouse.Domain.Users.DTOs.UserReadDto> _supplierLookupItems = new();
        private bool _isFilteringSuppliers;
        private bool _isNavigatingSuppliers;
        private string _supplierSearchText = string.Empty;
        private decimal? _lastSuggestedFractionalSalePrice;
        private decimal? _lastSuggestedFractionalSaleCost;
        private bool _isUpdatingFractionalSuggestions;
        private bool _isQuickPurchaseCreate;
        private string? _quickInitialSearch;
        private static string DefaultCategoryName => RaccoonWarehouse.Domain.Settings.BusinessProfile.DefaultProductCategoryName;
        private const string DefaultSubCategoryName = "مواد عامة";
        private const decimal DefaultNameSimilarityThreshold = 0.80m;
        public string? InitialItemCode { get; set; }
        public int? CreatedProductId { get; private set; }

        private const string PermissionArea = "Inventory.Products";
        private readonly IPermissionService _permissions;

        private bool EnsureAllowed(PermissionOperation operation)
        {
            if (_permissions.Can(PermissionArea, operation)) return true;
            MessageBox.Show(
                UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."),
                UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        public CreateProduct(
            IProductService productService,
            ICategoryService categoryService,
            ISubCategoryService subCategoryService,
            IBrandService brandService,
            IProductUnitService productUnitService,
            IUnitService unitService,
            IUserService userService,
            IPermissionService permissions)
        {
            _permissions = permissions;
            _productService = productService;
            _categoryService = categoryService;
            _subCategoryService = subCategoryService;
            _brandService = brandService;
            _productUnitService = productUnitService;
            _unitService = unitService;
            _userService = userService;


            InitializeComponent();
            UnitComboBox.Loaded += UnitComboBox_Loaded;
            SalePriceTextBox.TextChanged += FractionalSuggestionSourceChanged;
            PurchasePriceTextBox.TextChanged += FractionalSuggestionSourceChanged;
            FractionalPartsPerUnitTextBox.TextChanged += FractionalSuggestionSourceChanged;
            AllowFractionalSaleCheckBox.Checked += FractionalSuggestionSourceChanged;
            AllowFractionalSaleCheckBox.Unchecked += FractionalSuggestionSourceChanged;
            FractionalSalePriceTextBox.TextChanged += FractionalSuggestionValueChanged;
            FractionalSaleCostTextBox.TextChanged += FractionalSuggestionValueChanged;

            // Partial sale (selling a pack in pieces) is offered to pharmacies only. The entry
            // WrapPanel has a fixed ItemWidth, so a collapsed panel would still leave an empty slot:
            // take the five panels out. The named controls stay alive (unticked, empty), so
            // AddUnit_Click and ResetUnitEntryFields keep working and save "no partial sale".
            if (!RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersPartialSale)
            {
                foreach (var partialSaleControl in new FrameworkElement[]
                         {
                             AllowFractionalSaleCheckBox, FractionalPartsPerUnitTextBox, FractionalSalePriceTextBox,
                             FractionalSaleCostTextBox, FractionalPartNameTextBox
                         })
                {
                    if (partialSaleControl.Parent is FrameworkElement fieldPanel && fieldPanel.Parent is Panel entryPanel)
                        entryPanel.Children.Remove(fieldPanel);
                }
            }

            Loaded += async (_, _) =>
            {
                if (_isLoaded)
                    return;

                _isLoaded = true;
                if (!EnsureAllowed(PermissionOperation.Create))
                {
                    // The save buttons have no x:Name, and this window is opened from POS / invoices / stock-in too:
                    // tell the user once and close instead of letting them fill a form they cannot save.
                    Dispatcher.BeginInvoke(new Action(Close));
                    return;
                }
                await LoadDataAsync();
                if (_isQuickPurchaseCreate)
                {
                    await ConfigureQuickProductViewAsync();
                }
                else if (!string.IsNullOrWhiteSpace(InitialItemCode))
                    ITEMCODE.Text = InitialItemCode;
            };
        }

        public void ConfigureForPurchaseQuickCreate(string? initialSearch = null)
        {
            if (!RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersQuickProductAdd)
            {
                // The short form is a pharmacy feature. Other activities get the full product card
                // from the same entry, with the searched barcode or name already filled in.
                var search = initialSearch?.Trim();
                if (!string.IsNullOrWhiteSpace(search))
                {
                    if (long.TryParse(search, out _))
                        InitialItemCode = search;
                    else
                        NameTextBox.Text = search;
                }

                return;
            }

            _isQuickPurchaseCreate = true;
            _quickInitialSearch = initialSearch?.Trim();
            Title = UiText.T("إضافة منتج سريع", "Quick Product Creation");
            WindowState = WindowState.Normal;
            Width = 620;
            Height = 760;
            FullProductPageHero.Visibility = Visibility.Collapsed;
            FullProductPageContent.Visibility = Visibility.Collapsed;
            QuickProductEntryPanel.Visibility = Visibility.Visible;
        }

        // The short form never fails for a missing unit: the unit named "علبة", else the first unit
        // (lowest Id), else a new "علبة" unit. It reads the units this window already loaded, so the
        // only extra database call is the insert when no unit exists at all.
        private async Task<UnitLookupItem?> ResolveQuickProductUnitAsync()
        {
            const string boxUnitName = "علبة";
            var unit = _unitLookupItems.FirstOrDefault(x => string.Equals(x.Name?.Trim(), boxUnitName, StringComparison.Ordinal))
                ?? _unitLookupItems.OrderBy(x => x.Id).FirstOrDefault();
            if (unit != null)
                return unit;

            var created = await _unitService.CreateAsync(new RaccoonWarehouse.Domain.Units.DTOs.UnitWriteDto
            {
                Name = boxUnitName,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            });
            if (!created.Success || created.Data == null || created.Data.Id <= 0)
                return null;

            unit = new UnitLookupItem(created.Data.Id, boxUnitName, UiText.Translate(boxUnitName));
            _unitLookupItems.Add(unit);
            UnitComboBox.ItemsSource = _unitLookupItems.ToList();
            return unit;
        }

        private async Task ConfigureQuickProductViewAsync()
        {
            UnitLookupItem? quickUnit = null;
            try
            {
                quickUnit = await ResolveQuickProductUnitAsync();
            }
            catch (Exception)
            {
                // Shown below as "no unit"; the save button then explains it.
            }

            if (quickUnit != null)
            {
                UnitComboBox.SelectedValue = quickUnit.Id;
                QuickProductUnitText.Text = UiText.T("الوحدة: ", "Unit: ") + quickUnit.DisplayName;
            }
            else
            {
                QuickProductUnitText.Text = UiText.T("تعذر تجهيز وحدة للصنف", "A unit could not be prepared for the product");
            }

            if (!string.IsNullOrWhiteSpace(_quickInitialSearch))
            {
                if (long.TryParse(_quickInitialSearch, out _))
                    QuickProductBarcodeTextBox.Text = _quickInitialSearch;
                else
                    QuickProductNameTextBox.Text = _quickInitialSearch;
            }

            QuickProductTaxTextBox.Text = "0";
            QuickProductNameTextBox.Focus();
            QuickProductNameTextBox.SelectAll();
        }

        public void InitializeForSubCategory(int subCategoryId, string? subCategoryName = null)
        {
            _preferredSubCategoryId = subCategoryId;
            TryApplyPreferredSubCategory();
        }

        private async Task LoadDataAsync()
        {
            var categories = await _subCategoryService.GetAllAsync();
            SubCategoryComboBox.ItemsSource = categories.Data;
            SubCategoryComboBox.DisplayMemberPath = "Name";
            SubCategoryComboBox.SelectedValuePath = "Id";
            TryApplyPreferredSubCategory();

            var brands = await _brandService.GetAllAsync();
            BrandComboBox.ItemsSource = brands.Data;
            BrandComboBox.DisplayMemberPath = "Name";
            BrandComboBox.SelectedValuePath = "Id";

            var users = await _userService.GetAllAsync();
            _supplierLookupItems = users.Data?
                .Where(user => user.Role == UserRole.Supplier)
                .OrderBy(user => user.Name)
                .ToList() ?? new List<RaccoonWarehouse.Domain.Users.DTOs.UserReadDto>();
            SupplierComboBox.ItemsSource = _supplierLookupItems.ToList();
            SupplierComboBox.DisplayMemberPath = "Name";
            SupplierComboBox.SelectedValuePath = "Id";

            var units = await _unitService.GetAllAsync();
            _unitLookupItems = units.Data?
                .Select(unit => new UnitLookupItem(unit.Id, unit.Name, UiText.Translate(unit.Name)))
                .ToList() ?? new List<UnitLookupItem>();
            UnitComboBox.ItemsSource = _unitLookupItems.ToList();
            UnitComboBox.DisplayMemberPath = nameof(UnitLookupItem.DisplayName);
            UnitComboBox.SelectedValuePath = "Id";

            StatusComboBox.ItemsSource = Enum.GetValues(typeof(ProductStatus)).Cast<ProductStatus>();
            UiText.ApplyWindow(this);
        }

        private void SupplierComboBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (SupplierComboBox.Template.FindName("PART_EditableTextBox", SupplierComboBox) is TextBox textBox)
                textBox.TextChanged += SupplierComboBox_TextChanged;
        }

        private void SupplierComboBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key is not (Key.Down or Key.Up or Key.Enter) || SupplierComboBox.Items.Count == 0)
                return;

            _isNavigatingSuppliers = true;
            try
            {
                if (e.Key == Key.Down)
                    SupplierComboBox.SelectedIndex = Math.Min(SupplierComboBox.SelectedIndex + 1, SupplierComboBox.Items.Count - 1);
                else if (e.Key == Key.Up)
                    SupplierComboBox.SelectedIndex = Math.Max(SupplierComboBox.SelectedIndex - 1, 0);
                else if (SupplierComboBox.SelectedItem is RaccoonWarehouse.Domain.Users.DTOs.UserReadDto)
                    SupplierComboBox.IsDropDownOpen = false;
                else
                    return;

                RestoreSupplierSearchText();
                e.Handled = true;
            }
            finally
            {
                _isNavigatingSuppliers = false;
            }
        }

        private void RestoreSupplierSearchText()
        {
            if (SupplierComboBox.Template.FindName("PART_EditableTextBox", SupplierComboBox) is not TextBox textBox)
                return;

            textBox.Text = _supplierSearchText;
            textBox.CaretIndex = textBox.Text.Length;
            SupplierComboBox.IsDropDownOpen = true;
        }

        private void SupplierComboBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isFilteringSuppliers || _isNavigatingSuppliers || !SupplierComboBox.IsKeyboardFocusWithin)
                return;

            if (SupplierComboBox.Template.FindName("PART_EditableTextBox", SupplierComboBox) is not TextBox textBox)
                return;

            _supplierSearchText = textBox.Text.Trim();
            _isFilteringSuppliers = true;
            try
            {
                SupplierComboBox.SelectedValue = null;
                SupplierComboBox.ItemsSource = string.IsNullOrWhiteSpace(_supplierSearchText)
                    ? _supplierLookupItems.ToList()
                    : _supplierLookupItems.Where(user =>
                            (user.Name ?? string.Empty).Contains(_supplierSearchText, StringComparison.CurrentCultureIgnoreCase)
                            || (user.PhoneNumber ?? string.Empty).Contains(_supplierSearchText, StringComparison.CurrentCultureIgnoreCase))
                        .ToList();
                SupplierComboBox.IsDropDownOpen = true;
            }
            finally
            {
                _isFilteringSuppliers = false;
            }
        }

        private void TryApplyPreferredSubCategory()
        {
            if (!_preferredSubCategoryId.HasValue || SubCategoryComboBox == null)
                return;

            SubCategoryComboBox.SelectedValue = _preferredSubCategoryId.Value;
        }

        private void UnitComboBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (UnitComboBox.Template.FindName("PART_EditableTextBox", UnitComboBox) is TextBox textBox)
                textBox.TextChanged += UnitComboBox_TextChanged;
        }

        private void UnitComboBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key is not (Key.Down or Key.Up or Key.Enter) || UnitComboBox.Items.Count == 0)
                return;

            _isNavigatingUnits = true;
            try
            {
                if (e.Key == Key.Down)
                {
                    UnitComboBox.SelectedIndex = Math.Min(UnitComboBox.SelectedIndex + 1, UnitComboBox.Items.Count - 1);
                    RestoreUnitSearchText();
                    e.Handled = true;
                }
                else if (e.Key == Key.Up)
                {
                    UnitComboBox.SelectedIndex = Math.Max(UnitComboBox.SelectedIndex - 1, 0);
                    RestoreUnitSearchText();
                    e.Handled = true;
                }
                else if (UnitComboBox.SelectedIndex >= 0)
                {
                    if (UnitComboBox.SelectedItem is UnitLookupItem selectedUnit)
                    {
                        UnitComboBox.Text = selectedUnit.DisplayName;
                        UnitComboBox.SelectedValue = selectedUnit.Id;
                        UnitComboBox.IsDropDownOpen = false;
                        e.Handled = true;
                    }
                }
            }
            finally
            {
                _isNavigatingUnits = false;
            }
        }

        private void RestoreUnitSearchText()
        {
            if (UnitComboBox.Template.FindName("PART_EditableTextBox", UnitComboBox) is not TextBox textBox)
                return;

            textBox.Text = _unitSearchText;
            textBox.CaretIndex = textBox.Text.Length;
            UnitComboBox.IsDropDownOpen = true;
        }
        private void UnitComboBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isFilteringUnits || _isNavigatingUnits || !UnitComboBox.IsKeyboardFocusWithin)
                return;

            var textBox = UnitComboBox.Template.FindName("PART_EditableTextBox", UnitComboBox) as TextBox;
            if (textBox == null)
                return;

            var searchText = textBox.Text.Trim();
            _unitSearchText = searchText;

            if (UnitComboBox.SelectedItem is UnitLookupItem selectedUnit &&
                string.Equals(selectedUnit.DisplayName, searchText, StringComparison.CurrentCultureIgnoreCase))
            {
                return;
            }

            _isFilteringUnits = true;
            try
            {
                UnitComboBox.SelectedItem = null;
                UnitComboBox.SelectedValue = null;
                UnitComboBox.ItemsSource = string.IsNullOrWhiteSpace(searchText)
                    ? _unitLookupItems.ToList()
                    : _unitLookupItems.Where(unit => unit.DisplayName.Contains(searchText, StringComparison.CurrentCultureIgnoreCase)).ToList();
                UnitComboBox.IsDropDownOpen = true;
            }
            finally
            {
                _isFilteringUnits = false;
            }
        }

        private void CreateUnitBtn_Click(object sender, RoutedEventArgs e)
        {
            WindowManager.ShowDialog<CreateUnit>(WindowSizeType.SmallSquare, window =>
            {
                window.Closed += async (_, _) =>
                {
                    var units = await _unitService.GetAllAsync();
                    _unitLookupItems = units.Data?
                        .Select(unit => new UnitLookupItem(unit.Id, unit.Name, UiText.Translate(unit.Name)))
                        .ToList() ?? new List<UnitLookupItem>();
                    UnitComboBox.ItemsSource = _unitLookupItems.ToList();
                    if (window.CreatedUnitId.HasValue)
                        UnitComboBox.SelectedValue = window.CreatedUnitId.Value;
                };
            });
        }
        private void AddUnit_Click(object sender, RoutedEventArgs e)
        {
            if (UnitComboBox.SelectedValue == null)
            {
                MessageBox.Show(UiText.T("يرجى اختيار وحدة أولاً.", "Please choose a unit first."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!decimal.TryParse(SalePriceTextBox.Text, out var salePrice) ||
                !decimal.TryParse(PurchasePriceTextBox.Text, out var purchasePrice) ||
                !decimal.TryParse(QuantityPerUnitTextBox.Text, out var qty))
            {
                MessageBox.Show(UiText.T("يرجى إدخال أسعار وأرقام صحيحة.", "Please enter valid prices and numbers."), UiText.T("خطأ في الإدخال", "Input Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var allowFractionalSale = AllowFractionalSaleCheckBox.IsChecked == true;
            var fractionalParts = 0m;
            if (!string.IsNullOrWhiteSpace(FractionalPartsPerUnitTextBox.Text) &&
                !decimal.TryParse(FractionalPartsPerUnitTextBox.Text, out fractionalParts))
            {
                MessageBox.Show(UiText.T("يرجى إدخال عدد أجزاء صحيح.", "Please enter a valid number of parts per package."));
                return;
            }
            if (allowFractionalSale &&
                (fractionalParts < 2m || fractionalParts != decimal.Truncate(fractionalParts)))
            {
                MessageBox.Show(UiText.T("عدد الأجزاء يجب أن يكون رقماً صحيحاً أكبر من 1.", "Parts per package must be a whole number greater than 1."));
                return;
            }

            var fractionalSalePrice = ParseOptionalFractionalValue(FractionalSalePriceTextBox.Text, "Partial Sale Price", true);
            var fractionalSaleCost = ParseOptionalFractionalValue(FractionalSaleCostTextBox.Text, "Partial Sale Cost", false);
            if (allowFractionalSale &&
                (!fractionalSalePrice.HasValue || !fractionalSaleCost.HasValue))
            {
                MessageBox.Show(UiText.T(
                    "يجب إدخال سعر البيع والتكلفة للبيع الجزئي.",
                    "Partial sale price and cost are required when fractional sale is enabled."));
                return;
            }

            var selectedUnitId = (int)UnitComboBox.SelectedValue;
            if (_productUnits.Any(u => u.UnitId == selectedUnitId))
            {
                MessageBox.Show(UiText.T("لا يمكن تكرار نفس الوحدة أكثر من مرة للصنف نفسه.", "The same unit cannot be added more than once for the same product."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var unitDto = new ProductUnitWriteDto
            {
                UnitId = selectedUnitId,
                 AlternateBarcodes = ParseAlternateBarcodes(AlternateBarcodeTextBox.Text),
                 AlternateBarcode = ParseAlternateBarcodes(AlternateBarcodeTextBox.Text).FirstOrDefault(),
                SalePrice = salePrice,
                PurchasePrice = purchasePrice,
                QuantityPerUnit = qty,
                AllowFractionalSale = allowFractionalSale,
                FractionalPartsPerUnit = allowFractionalSale ? fractionalParts : 0m,
                FractionalSalePrice = allowFractionalSale ? fractionalSalePrice : null,
                FractionalSaleCost = allowFractionalSale ? fractionalSaleCost : null,
                FractionalPartName = allowFractionalSale && !string.IsNullOrWhiteSpace(FractionalPartNameTextBox.Text)
                    ? FractionalPartNameTextBox.Text.Trim()
                    : null,
                IsBaseUnit = IsBaseUnitCheckBox.IsChecked == true,
                IsDefaultSaleUnit = IsDefaultSaleUnitCheckBox.IsChecked == true,
                IsDefaultPurchaseUnit = IsDefaultPurchaseUnitCheckBox.IsChecked == true,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            };

            _productUnits.Add(unitDto);
            NormalizeUnitFlags(_productUnits);
            RebuildUnitsPanel();
            ResetUnitEntryFields();
        }

        private void RebuildUnitsPanel()
        {
            UnitsStackPanel.Children.Clear();
            foreach (var unit in _productUnits)
                AddUnitRow(unit, UnitComboBoxItemText(unit.UnitId));
            UiText.ApplyTranslations(UnitsStackPanel);
        }

        private string UnitComboBoxItemText(int unitId)
        {
            var selected = _unitLookupItems.FirstOrDefault(x => x.Id == unitId);
            return selected?.DisplayName ?? unitId.ToString();
        }

        private void AddUnitRow(ProductUnitWriteDto unit, string unitName)
        {
            var row = new WrapPanel
            {
                Margin = new Thickness(0, 0, 0, 10),
                FlowDirection = UiText.CurrentFlowDirection,
                Tag = unit
            };

            row.Children.Add(CreateUnitInfoBlock(UiText.T("الوحدة", "Unit"), unitName));
            row.Children.Add(CreateUnitInfoBlock(UiText.T("سعر البيع", "Sale Price"), unit.SalePrice.ToString()));
            row.Children.Add(CreateUnitInfoBlock(UiText.T("سعر الشراء", "Purchase Price"), unit.PurchasePrice.ToString()));
            row.Children.Add(CreateUnitInfoBlock(UiText.T("الكمية", "Quantity"), unit.QuantityPerUnit.ToString()));
            row.Children.Add(CreateUnitInfoBlock(UiText.T("بيع جزئي", "Fractional sale"), unit.AllowFractionalSale ? UiText.T("نعم", "Yes") : UiText.T("لا", "No")));
            row.Children.Add(CreateUnitInfoBlock(UiText.T("الأجزاء لكل عبوة", "Parts per package"), unit.FractionalPartsPerUnit > 0 ? unit.FractionalPartsPerUnit.ToString("0") : "-"));
            row.Children.Add(CreateUnitInfoBlock(UiText.T("اسم الجزء", "Fraction name"), unit.FractionalPartName ?? "-"));
            row.Children.Add(CreateUnitInfoBlock(UiText.T("الرمز المماثل", "Alternate barcode"), unit.AlternateBarcode ?? "-"));
            row.Children.Add(CreateUnitInfoBlock(UiText.T("أساسية", "Primary"), unit.IsBaseUnit ? UiText.T("نعم", "Yes") : UiText.T("لا", "No")));
            row.Children.Add(CreateUnitInfoBlock(UiText.T("بيع", "Sale"), unit.IsDefaultSaleUnit ? UiText.T("افتراضي", "Default") : "-"));
            row.Children.Add(CreateUnitInfoBlock(UiText.T("شراء", "Purchase"), unit.IsDefaultPurchaseUnit ? UiText.T("افتراضي", "Default") : "-"));

            // Partial sale is offered to pharmacies only. Collapse (do not remove) the three
            // partial-sale blocks, so row.Children[7] below is still the barcode block.
            if (!RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersPartialSale)
            {
                for (var index = 4; index <= 6; index++)
                    row.Children[index].Visibility = Visibility.Collapsed;
            }

            if (row.Children.Count > 7 && row.Children[7] is StackPanel alternateBarcodePanel && alternateBarcodePanel.Children[1] is TextBlock alternateBarcodeText)
                alternateBarcodeText.Text = string.Join(Environment.NewLine, unit.AlternateBarcodes.Count > 0 ? unit.AlternateBarcodes : new[] { unit.AlternateBarcode }.Where(value => !string.IsNullOrWhiteSpace(value)));

            var removeButton = new Button
            {
                Content = UiText.T("حذف", "Delete"),
                Width = 100,
                Height = 42,
                Margin = new Thickness(10, 22, 0, 0),
                Background = Brushes.Firebrick,
                Foreground = Brushes.White,
                BorderBrush = Brushes.Transparent
            };

            removeButton.Click += (_, _) =>
            {
                _productUnits.Remove(unit);
                NormalizeUnitFlags(_productUnits);
                RebuildUnitsPanel();
            };

            row.Children.Add(removeButton);
            UnitsStackPanel.Children.Add(row);
        }

        private static StackPanel CreateUnitInfoBlock(string label, string value)
        {
            var panel = new StackPanel
            {
                Width = 150,
                Margin = new Thickness(0, 0, 14, 10),
                FlowDirection = UiText.CurrentFlowDirection
            };

            panel.Children.Add(new TextBlock
            {
                Text = label,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            });

            panel.Children.Add(new TextBox
            {
                Text = value,
                IsReadOnly = true,
                Height = 42,
                Padding = new Thickness(10, 0, 10, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Brushes.White,
                BorderBrush = Brushes.LightGray,
                FlowDirection = UiText.CurrentFlowDirection,
                TextAlignment = UiText.IsEnglish ? TextAlignment.Left : TextAlignment.Right
            });

            return panel;
        }

        private static void NormalizeUnitFlags(List<ProductUnitWriteDto> units)
        {
            if (units.Count == 0)
                return;

            if (units.Count == 1)
            {
                units[0].IsBaseUnit = true;
                units[0].IsDefaultSaleUnit = true;
                units[0].IsDefaultPurchaseUnit = true;
                return;
            }

            var baseUnit = units.FirstOrDefault(u => u.IsBaseUnit) ?? units[0];
            var saleUnit = units.FirstOrDefault(u => u.IsDefaultSaleUnit) ?? baseUnit;
            var purchaseUnit = units.FirstOrDefault(u => u.IsDefaultPurchaseUnit) ?? baseUnit;

            foreach (var unit in units)
            {
                unit.IsBaseUnit = ReferenceEquals(unit, baseUnit);
                unit.IsDefaultSaleUnit = ReferenceEquals(unit, saleUnit);
                unit.IsDefaultPurchaseUnit = ReferenceEquals(unit, purchaseUnit);
            }
        }

        private static string? ValidateUnits(List<ProductUnitWriteDto> units)
        {
            if (units.Count == 0)
                return UiText.T("يجب إضافة وحدة واحدة على الأقل.", "At least one unit must be added.");

            if (units.Any(u => u.QuantityPerUnit <= 0))
                return UiText.T("الكمية لكل وحدة يجب أن تكون أكبر من صفر.", "Quantity per unit must be greater than zero.");

            if (units.Any(u => u.SalePrice <= 0))
                return UiText.T("سعر البيع يجب أن يكون أكبر من صفر لكل وحدة.", "Sale price must be greater than zero for every unit.");

            if (false && units.Any(u => u.AllowFractionalSale &&
                              (u.FractionalPartsPerUnit < 2m || u.FractionalPartsPerUnit != decimal.Truncate(u.FractionalPartsPerUnit))))
                return UiText.T("عدد الأجزاء للبيع الجزئي يجب أن يكون رقماً صحيحاً أكبر من 1.", "Parts per package must be a whole number greater than 1 for fractional sale.");

            if (units.GroupBy(u => u.UnitId).Any(g => g.Count() > 1))
                return UiText.T("لا يمكن تكرار نفس الوحدة أكثر من مرة.", "The same unit cannot be repeated more than once.");

            return null;
        }

        private void FractionalSuggestionSourceChanged(object? sender, RoutedEventArgs e)
        {
            SuggestFractionalPrices();
        }

        private void FractionalSuggestionSourceChanged(object? sender, TextChangedEventArgs e)
        {
            SuggestFractionalPrices();
        }

        private void FractionalSuggestionValueChanged(object? sender, TextChangedEventArgs e)
        {
            if (_isUpdatingFractionalSuggestions)
                return;

            if (sender == FractionalSalePriceTextBox && _lastSuggestedFractionalSalePrice.HasValue &&
                (!decimal.TryParse(FractionalSalePriceTextBox.Text, out var price) || price != _lastSuggestedFractionalSalePrice.Value))
                _lastSuggestedFractionalSalePrice = null;

            if (sender == FractionalSaleCostTextBox && _lastSuggestedFractionalSaleCost.HasValue &&
                (!decimal.TryParse(FractionalSaleCostTextBox.Text, out var cost) || cost != _lastSuggestedFractionalSaleCost.Value))
                _lastSuggestedFractionalSaleCost = null;
        }

        private void SuggestFractionalPrices()
        {
            if (_isUpdatingFractionalSuggestions || AllowFractionalSaleCheckBox.IsChecked != true ||
                !decimal.TryParse(SalePriceTextBox.Text, out var salePrice) || salePrice <= 0m ||
                !decimal.TryParse(PurchasePriceTextBox.Text, out var purchasePrice) || purchasePrice < 0m ||
                !decimal.TryParse(FractionalPartsPerUnitTextBox.Text, out var parts) ||
                parts < 2m || parts != decimal.Truncate(parts))
                return;

            var suggestedPrice = Math.Round(salePrice / parts, 3, MidpointRounding.AwayFromZero);
            var suggestedCost = Math.Round(purchasePrice / parts, 3, MidpointRounding.AwayFromZero);
            _isUpdatingFractionalSuggestions = true;
            try
            {
                if (string.IsNullOrWhiteSpace(FractionalSalePriceTextBox.Text) ||
                    (_lastSuggestedFractionalSalePrice.HasValue && decimal.TryParse(FractionalSalePriceTextBox.Text, out var currentPrice) && currentPrice == _lastSuggestedFractionalSalePrice.Value))
                {
                    FractionalSalePriceTextBox.Text = suggestedPrice.ToString("0.###");
                    _lastSuggestedFractionalSalePrice = suggestedPrice;
                }

                if (string.IsNullOrWhiteSpace(FractionalSaleCostTextBox.Text) ||
                    (_lastSuggestedFractionalSaleCost.HasValue && decimal.TryParse(FractionalSaleCostTextBox.Text, out var currentCost) && currentCost == _lastSuggestedFractionalSaleCost.Value))
                {
                    FractionalSaleCostTextBox.Text = suggestedCost.ToString("0.###");
                    _lastSuggestedFractionalSaleCost = suggestedCost;
                }
            }
            finally
            {
                _isUpdatingFractionalSuggestions = false;
            }
        }

        private static List<string> ParseAlternateBarcodes(string? text)
            => (text ?? string.Empty)
                .Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(10)
                .ToList();

        private static decimal? ParseOptionalFractionalValue(string text, string fieldName, bool greaterThanZero)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            if (!decimal.TryParse(text, out var value) || (greaterThanZero ? value <= 0m : value < 0m))
                throw new Exception($"{fieldName} must be numeric and {(greaterThanZero ? "greater than zero" : "zero or greater")}.");

            return Math.Round(value, 3);
        }

        private async Task<int> EnsureDefaultSubCategoryAsync()
        {
            var categoriesResult = await _categoryService.GetAllAsync();
            var parentCategory = categoriesResult.Data?
                .Select(category => new
                {
                    Category = category,
                    Similarity = CalculateNameSimilarity(category.Name, DefaultCategoryName)
                })
                .Where(item => item.Similarity >= DefaultNameSimilarityThreshold)
                .OrderByDescending(item => item.Similarity)
                .Select(item => item.Category)
                .FirstOrDefault();

            var parentCategoryId = parentCategory?.Id;

            if (!parentCategoryId.HasValue)
            {
                var categoryResult = await _categoryService.CreateAsync(new CategoryWriteDto
                {
                    Name = DefaultCategoryName,
                    Description = "Default category for products without a selected subcategory.",
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                });

                if (!categoryResult.Success || categoryResult.Data == null)
                    throw new InvalidOperationException(categoryResult.Message ?? "The default category could not be created.");

                parentCategoryId = categoryResult.Data.Id;
            }

            var subCategoriesResult = await _subCategoryService.GetAllAsync();
            var existingSubCategory = subCategoriesResult.Data?
                .Where(subCategory => subCategory.ParentCategoryId == parentCategoryId.Value)
                .Select(subCategory => new
                {
                    SubCategory = subCategory,
                    Similarity = CalculateNameSimilarity(subCategory.Name, DefaultSubCategoryName)
                })
                .Where(item => item.Similarity >= DefaultNameSimilarityThreshold)
                .OrderByDescending(item => item.Similarity)
                .Select(item => item.SubCategory)
                .FirstOrDefault();

            if (existingSubCategory != null)
                return existingSubCategory.Id;

            var createSubCategoryResult = await _subCategoryService.CreateAsync(new Domain.SubCategories.DTOs.SubCategoryWriteDto
            {
                Name = DefaultSubCategoryName,
                Description = "Default subcategory for products without a selected subcategory.",
                ParentCategoryId = parentCategoryId.Value,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            });

            if (createSubCategoryResult.Success && createSubCategoryResult.Data != null)
                return createSubCategoryResult.Data.Id;

            // If another process created it at the same time, reuse the existing row.
            subCategoriesResult = await _subCategoryService.GetAllAsync();
            existingSubCategory = subCategoriesResult.Data?
                .Where(subCategory => subCategory.ParentCategoryId == parentCategoryId.Value)
                .Select(subCategory => new
                {
                    SubCategory = subCategory,
                    Similarity = CalculateNameSimilarity(subCategory.Name, DefaultSubCategoryName)
                })
                .Where(item => item.Similarity >= DefaultNameSimilarityThreshold)
                .OrderByDescending(item => item.Similarity)
                .Select(item => item.SubCategory)
                .FirstOrDefault();

            if (existingSubCategory != null)
                return existingSubCategory.Id;

            throw new InvalidOperationException(createSubCategoryResult.Message ?? "The default subcategory could not be created.");
        }

        private static decimal CalculateNameSimilarity(string? left, string? right)
        {
            var leftName = NormalizeLookupName(left);
            var rightName = NormalizeLookupName(right);
            if (leftName.Length == 0 || rightName.Length == 0)
                return 0m;
            if (leftName == rightName)
                return 1m;

            var distances = new int[leftName.Length + 1, rightName.Length + 1];
            for (var i = 0; i <= leftName.Length; i++)
                distances[i, 0] = i;
            for (var j = 0; j <= rightName.Length; j++)
                distances[0, j] = j;

            for (var i = 1; i <= leftName.Length; i++)
            {
                for (var j = 1; j <= rightName.Length; j++)
                {
                    var substitutionCost = leftName[i - 1] == rightName[j - 1] ? 0 : 1;
                    distances[i, j] = Math.Min(
                        Math.Min(distances[i - 1, j] + 1, distances[i, j - 1] + 1),
                        distances[i - 1, j - 1] + substitutionCost);
                }
            }

            var maxLength = Math.Max(leftName.Length, rightName.Length);
            return 1m - (decimal)distances[leftName.Length, rightName.Length] / maxLength;
        }

        private static string NormalizeLookupName(string? value)
        {
            return new string((value ?? string.Empty)
                .Where(character => !char.IsWhiteSpace(character))
                .Select(char.ToUpperInvariant)
                .ToArray());
        }

        private void ResetUnitEntryFields()
        {
            UnitComboBox.SelectedIndex = -1;
            SalePriceTextBox.Clear();
            PurchasePriceTextBox.Clear();
            QuantityPerUnitTextBox.Clear();
            AllowFractionalSaleCheckBox.IsChecked = false;
            FractionalPartsPerUnitTextBox.Clear();
            FractionalSalePriceTextBox.Clear();
            FractionalSaleCostTextBox.Clear();
            _lastSuggestedFractionalSalePrice = null;
            _lastSuggestedFractionalSaleCost = null;
            FractionalPartNameTextBox.Clear();
            AlternateBarcodeTextBox.Clear();
            IsBaseUnitCheckBox.IsChecked = false;
            IsDefaultSaleUnitCheckBox.IsChecked = false;
            IsDefaultPurchaseUnitCheckBox.IsChecked = false;
        }

        private void QuickProductField_KeyDown(object sender, KeyEventArgs e)
        {
            if (!_isQuickPurchaseCreate || e.Key != Key.Enter)
                return;

            e.Handled = true;
            if (ReferenceEquals(sender, QuickProductNameTextBox))
            {
                QuickProductBarcodeTextBox.Focus();
                QuickProductBarcodeTextBox.SelectAll();
            }
            else if (ReferenceEquals(sender, QuickProductBarcodeTextBox))
            {
                QuickProductTaxTextBox.Focus();
                QuickProductTaxTextBox.SelectAll();
            }
            else if (ReferenceEquals(sender, QuickProductTaxTextBox))
            {
                QuickProductCostTextBox.Focus();
                QuickProductCostTextBox.SelectAll();
            }
            else if (ReferenceEquals(sender, QuickProductCostTextBox))
            {
                QuickProductSaleTextBox.Focus();
                QuickProductSaleTextBox.SelectAll();
            }
            else if (ReferenceEquals(sender, QuickProductSaleTextBox))
            {
                QuickProductSaveButton.Focus();
            }
        }

        private void QuickProductSaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_isQuickPurchaseCreate)
                return;

            var name = QuickProductNameTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(UiText.T("اسم المنتج مطلوب.", "Product name is required."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                QuickProductNameTextBox.Focus();
                return;
            }

            if (!long.TryParse(QuickProductBarcodeTextBox.Text.Trim(), out var itemCode) || itemCode <= 0)
            {
                MessageBox.Show(UiText.T("الباركود يجب أن يكون رقماً صحيحاً.", "Barcode must be a valid positive number."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                QuickProductBarcodeTextBox.Focus();
                return;
            }

            if (!decimal.TryParse(QuickProductTaxTextBox.Text.Trim(), out var taxRate) || taxRate < 0m || taxRate > 100m)
            {
                MessageBox.Show(UiText.T("نسبة الضريبة غير صحيحة.", "Tax percentage is invalid."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                QuickProductTaxTextBox.Focus();
                return;
            }

            if (!decimal.TryParse(QuickProductCostTextBox.Text.Trim(), out var purchasePrice) || purchasePrice < 0m)
            {
                MessageBox.Show(UiText.T("تكلفة الشراء غير صحيحة.", "Purchase cost is invalid."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                QuickProductCostTextBox.Focus();
                return;
            }

            if (!decimal.TryParse(QuickProductSaleTextBox.Text.Trim(), out var salePrice) || salePrice <= 0m)
            {
                MessageBox.Show(UiText.T("سعر البيع يجب أن يكون أكبر من صفر.", "Sale price must be greater than zero."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                QuickProductSaleTextBox.Focus();
                return;
            }

            if (UnitComboBox.SelectedValue is not int pieceUnitId || pieceUnitId <= 0)
            {
                MessageBox.Show(UiText.T("تعذر تجهيز وحدة للصنف. أضف وحدة من شاشة الوحدات ثم أعد المحاولة.", "A unit could not be prepared for the product. Add a unit from the units screen and try again."), UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            NameTextBox.Text = name;
            ITEMCODE.Text = itemCode.ToString();
            TaxExemptCheckBox.IsChecked = false;
            TaxRate.Text = taxRate.ToString(CultureInfo.InvariantCulture);
            StatusComboBox.SelectedItem = ProductStatus.InStock;
            QuantityPerUnitTextBox.Text = "1";
            PurchasePriceTextBox.Text = purchasePrice.ToString(CultureInfo.InvariantCulture);
            SalePriceTextBox.Text = salePrice.ToString(CultureInfo.InvariantCulture);
            UnitComboBox.SelectedValue = pieceUnitId;
            AllowFractionalSaleCheckBox.IsChecked = false;
            IsBaseUnitCheckBox.IsChecked = true;
            IsDefaultSaleUnitCheckBox.IsChecked = true;
            IsDefaultPurchaseUnitCheckBox.IsChecked = true;

            _productUnits.Clear();
            AddUnit_Click(this, new RoutedEventArgs());
            if (_productUnits.Count == 1)
                Button_Click_1(sender, e);
        }

        private async void Button_Click_1(object sender, RoutedEventArgs e)
        {
            if (!EnsureAllowed(PermissionOperation.Create)) return;
            try
            {
                NormalizeUnitFlags(_productUnits);
                var unitsValidation = ValidateUnits(_productUnits);
                if (unitsValidation != null)
                {
                    MessageBox.Show(unitsValidation, UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var subCategoryId = SubCategoryComboBox.SelectedValue is int selectedSubCategoryId
                    && selectedSubCategoryId > 0
                    ? selectedSubCategoryId
                    : await EnsureDefaultSubCategoryAsync();

                var dto = new ProductWriteDto
                {
                    Name = NameTextBox.Text,
                    ITEMCODE = long.TryParse(ITEMCODE.Text, out var itemCode) ? itemCode : (long?)null,
                    Description = DescriptionTextBox.Text,
                    Status = (ProductStatus)(StatusComboBox.SelectedValue ?? ProductStatus.InStock),
                    TaxExempt = TaxExemptCheckBox.IsChecked ?? false,
                    TaxRate = decimal.TryParse(TaxRate.Text, out var rate) ? rate : 0m,
                    MiniQuantity = decimal.TryParse(MinimumQuantityTextBox.Text, out var minQty) ? minQty : (decimal?)null,
                    BrandId = BrandComboBox.SelectedValue != null ? (int)BrandComboBox.SelectedValue : (int?)null,
                    SupplierId = SupplierComboBox.SelectedValue is int supplierId && supplierId > 0 ? supplierId : null,
                    AgentName = AgentNameTextBox.Text.Trim(),
                    SubCategoryId = subCategoryId,
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                };

                foreach (var unit in _productUnits)
                {
                    unit.UnTaxedPrice = unit.SalePrice;
                }

                var result = await _productService.CreateAsync(dto);
                if (!result.Success)
                {
                    MessageBox.Show($"{UiText.T("فشل في إنشاء المنتج", "Failed to create the product")}: {result.Message}", UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                var productId = result.Data.Id;
                foreach (var unit in _productUnits)
                {
                    unit.ProductId = productId;
                    unit.CreatedDate = DateTime.Now;
                    unit.UpdatedDate = DateTime.Now;
                    var unitResult = await _productUnitService.CreateAsync(unit);
                    if (!unitResult.Success)
                    {
                        MessageBox.Show(
                            $"{UiText.T("فشل إنشاء وحدة المنتج", "Failed to create the product unit")}: {unitResult.Message}",
                            UiText.T("خطأ", "Error"),
                            MessageBoxButton.OK,
                            MessageBoxImage.Error);
                        return;
                    }
                }

                MessageBox.Show(UiText.T("تم إنشاء المنتج والوحدات بنجاح!", "The product and units were created successfully!"), UiText.T("نجاح", "Success"), MessageBoxButton.OK, MessageBoxImage.Information);
                CatalogRefreshNotifier.NotifyCatalogChanged();
                CreatedProductId = productId;
                Close();
            }
            catch (Exception ex)
            {
                RaccoonWarehouse.Common.Diagnostics.ErrorLogger.Log("Product", "Create product", ex);
                MessageBox.Show($"{UiText.T("خطأ", "Error")}: {ex.Message}", UiText.T("استثناء", "Exception"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ClearForm()
        {
            NameTextBox.Text = string.Empty;
            ITEMCODE.Text = string.Empty;
            DescriptionTextBox.Text = string.Empty;
            MinimumQuantityTextBox.Text = string.Empty;
            TaxRate.Text = string.Empty;
            TaxExemptCheckBox.IsChecked = false;
            BrandComboBox.SelectedIndex = -1;
            SubCategoryComboBox.SelectedIndex = -1;
            StatusComboBox.SelectedIndex = -1;
            _productUnits.Clear();
            UnitsStackPanel.Children.Clear();
            ResetUnitEntryFields();
        }

        private void Button_Click_2(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void UploadButton_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                Title = UiText.T("اختر صورة المنتج", "Choose Product Image"),
                Filter = "Image Files|*.jpg;*.jpeg;*.png;*.bmp;*.gif"
            };

            if (openFileDialog.ShowDialog() != true)
                return;

            var filePath = openFileDialog.FileName;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(filePath);
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
        }

        private sealed record UnitLookupItem(int Id, string Name, string DisplayName);
    }
}
