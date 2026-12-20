using AutoMapper;
using RaccoonWarehouse.Application.Service.Categories;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Categories.DTOs;
using RaccoonWarehouse.Core.Permissions;
using PermissionOperation = RaccoonWarehouse.Domain.Enums.PermissionOperation;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Categories
{
    public partial class CreateCategory : Window
    {
        private readonly ICategoryService _categoryService;
        private readonly IMapper _mapper;
        private readonly ILoadingService _loadingService;

        private const string PermissionArea = "Inventory.Categories";
        private readonly IPermissionService _permissions;

        public CreateCategory(ICategoryService categoryService, IMapper mapper, ILoadingService loadingService, IPermissionService permissions)
        {
            _permissions = permissions;
            _categoryService = categoryService;
            _mapper = mapper;
            _loadingService = loadingService;

            InitializeComponent();
            UiText.ApplyWindow(this);
            if (!_permissions.Can(PermissionArea, PermissionOperation.Create)) CreateCategoryBtn.Visibility = Visibility.Collapsed;
        }

        private void TextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
        }

        private void Button_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private bool EnsureAllowed(PermissionOperation operation)
        {
            if (_permissions.Can(PermissionArea, operation)) return true;
            MessageBox.Show(
                UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."),
                UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private async void Button_Click_1(object sender, RoutedEventArgs e)
        {
            if (!EnsureAllowed(PermissionOperation.Create)) return;
            var loadingShown = false;

            void HideLoadingIfShown()
            {
                if (!loadingShown)
                    return;

                _loadingService.Hide();
                loadingShown = false;
            }

            try
            {
                if (string.IsNullOrWhiteSpace(Name.Text))
                {
                    MessageBox.Show(UiText.T("يرجى إدخال اسم فئة صالح.", "Please enter a valid category name."));
                    return;
                }

                CreateCategoryBtn.IsEnabled = false;
                _loadingService.Show();
                loadingShown = true;

                var categoryWriteDto = new CategoryWriteDto
                {
                    Name = Name.Text.Trim(),
                    Description = string.IsNullOrWhiteSpace(Description.Text) ? null : Description.Text.Trim(),
                };

                var result = await _categoryService.CreateAsync(categoryWriteDto);
                if (result.Success)
                {
                    HideLoadingIfShown();
                    MessageBox.Show(UiText.T("تمت إضافة الفئة بنجاح.", "The category was added successfully."));
                    Name.Clear();
                    Description.Clear();
                }
                else
                {
                    HideLoadingIfShown();
                    MessageBox.Show(result.Message ?? UiText.T("فشل إنشاء الفئة.", "Failed to create the category."));
                }
            }
            catch (Exception ex)
            {
                HideLoadingIfShown();
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء إنشاء الفئة", "An error occurred while creating the category")}: {ex.Message}");
            }
            finally
            {
                HideLoadingIfShown();
                CreateCategoryBtn.IsEnabled = true;
            }
        }
    }
}
