using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Accounting.Services;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Common.Loading;
using IPermissionService = RaccoonWarehouse.Core.Permissions.IPermissionService;
using PermissionOperation = RaccoonWarehouse.Domain.Enums.PermissionOperation;
using RaccoonWarehouse.Domain.Accounting.Accounts;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace RaccoonWarehouse.Accounting.ViewModels
{
    public partial class AccountTreeViewModel : ObservableObject
    {
        private readonly IAccountService _accountService;
        private readonly IDialogService _dialogService;
        private readonly IServiceProvider _serviceProvider;
        private readonly ILoadingService _loadingService;
        private readonly IPermissionService _permissions;

        [ObservableProperty]
        private ObservableCollection<AccountTreeNode> rootAccounts = new();

        [ObservableProperty]
        private AccountTreeNode? selectedAccount;

        [ObservableProperty]
        private bool isBusy;

        [ObservableProperty]
        private string? selectedBalanceText;

        [ObservableProperty]
        private string searchText = string.Empty;

        [ObservableProperty]
        private bool showInactive = true;

        // Details-panel edit fields (filled from the selected account).
        [ObservableProperty]
        private string editName = string.Empty;

        [ObservableProperty]
        private string? editDescription;

        [ObservableProperty]
        private bool editIsPosting;

        [ObservableProperty]
        private bool editAllowManualEntry = true;

        public AccountTreeViewModel(IAccountService accountService, IDialogService dialogService, IServiceProvider serviceProvider, ILoadingService loadingService, IPermissionService permissions)
        {
            _permissions = permissions;
            _accountService = accountService;
            _dialogService = dialogService;
            _serviceProvider = serviceProvider;
            _loadingService = loadingService;
        }

        partial void OnSelectedAccountChanged(AccountTreeNode? value)
        {
            SelectedBalanceText = null;
            EditName = value?.Name ?? string.Empty;
            EditDescription = value?.Description;
            EditIsPosting = value?.IsPosting ?? false;
            EditAllowManualEntry = value?.AllowManualEntry ?? true;
        }

        partial void OnSearchTextChanged(string value) => ApplyFilter();

        partial void OnShowInactiveChanged(bool value) => ApplyFilter();

        /// <summary>
        /// Loads the tree without any UI messages; returns an error text or null.
        /// The caller owns the loading window and shows the error after hiding it.
        /// </summary>
        public async Task<string?> LoadTreeAsync()
        {
            if (IsBusy) return null;
            IsBusy = true;
            var selectedId = SelectedAccount?.Id;
            try
            {
                var tree = await _accountService.GetTreeAsync();
                RootAccounts = new ObservableCollection<AccountTreeNode>(tree.Select(MapNode));
                SelectedAccount = null;
                ApplyFilter();

                if (selectedId.HasValue)
                {
                    var path = FindPath(selectedId.Value);
                    if (path != null)
                        SelectNode(path[^1]);
                }

                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public async Task RefreshAsync()
        {
            string? error;
            _loadingService.Show();
            try
            {
                error = await LoadTreeAsync();
            }
            finally
            {
                _loadingService.Hide();
            }

            if (error != null)
                ShowError("تعذر تحميل الحسابات", error);
        }

        private const string ChartArea = "Accounting.ChartOfAccounts";

        private bool IsDenied(PermissionOperation operation)
        {
            if (_permissions.Can(ChartArea, operation)) return false;
            MessageBox.Show(RaccoonWarehouse.Helpers.Localization.UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."), RaccoonWarehouse.Helpers.Localization.UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return true;
        }

        [RelayCommand]
        public async Task SaveAsync()
        {
            if (IsDenied(PermissionOperation.Edit)) return;
            var target = SelectedAccount;
            if (target == null || IsBusy) return;

            if (string.IsNullOrWhiteSpace(EditName))
            {
                MessageBox.Show("اسم الحساب مطلوب.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var name = EditName.Trim();
            var description = string.IsNullOrWhiteSpace(EditDescription) ? null : EditDescription.Trim();
            var isPosting = EditIsPosting;
            var allowManualEntry = EditAllowManualEntry;

            var error = await RunAsync(() => _accountService.UpdateAsync(target.Id, name, description, isPosting, allowManualEntry));
            if (error != null)
            {
                ShowError("تعذر حفظ الحساب", error);
                return;
            }

            target.Name = name;
            target.EditName = name;
            target.Description = description;
            target.IsPosting = isPosting;
            target.AllowManualEntry = allowManualEntry;
            target.IsNew = false;
            target.TouchVisuals();
            MessageBox.Show("تم حفظ الحساب.", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        [RelayCommand]
        public Task AddChildAsync(AccountTreeNode? node) => AddAccountAsync(node, null);

        [RelayCommand]
        public Task AddSubgroupAsync(AccountTreeNode? node) => AddAccountAsync(node, false);

        private async Task AddAccountAsync(AccountTreeNode? node, bool? presetIsPosting)
        {
            if (IsDenied(PermissionOperation.Create)) return;
            var parent = node ?? SelectedAccount;
            if (parent == null || IsBusy) return;

            if (parent.IsPosting)
            {
                MessageBox.Show("ما بتقدر تضيف حساب تحت حساب ترحيل. حوّله لمجموعة أولاً (إذا ما عليه حركات).",
                    "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!parent.IsActive)
            {
                MessageBox.Show("الحساب الأب معطّل. فعّله أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var existingCodes = RootAccounts
                .SelectMany(Flatten)
                .Select(x => x.DisplayCode)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList();

            var request = new AddAccountDialogRequest
            {
                ParentId = parent.Id,
                ParentName = parent.Name,
                ParentCode = parent.DisplayCode,
                ParentLevel = parent.AccountLevel ?? 1,
                ParentChildCount = parent.Children.Count,
                PresetIsPosting = presetIsPosting,
                DefaultNature = parent.AccountNature ?? "Debit",
                DefaultCategory = parent.AccountCategory ?? "Expense",
                ExistingCodes = existingCodes
            };

            Account? created;
            try
            {
                created = await _dialogService.ShowAddAccountDialogAsync(request);
            }
            catch (Exception ex)
            {
                ShowError("تعذر إضافة الحساب", ex.Message);
                return;
            }

            if (created == null)
                return;

            var child = new AccountTreeNode
            {
                Id = created.Id,
                Code = created.Code,
                AccountCode = created.AccountCode,
                AccountLevel = created.AccountLevel,
                AccountNature = created.AccountNature,
                AccountCategory = created.AccountCategory,
                AccountTypeCode = created.AccountTypeCode,
                Name = created.Name,
                Description = created.Description,
                IsPosting = created.IsPosting,
                IsActive = created.IsActive,
                AllowManualEntry = created.AllowManualEntry,
                ParentAccountId = created.ParentAccountId,
                IsExpanded = false,
                IsEditing = false,
                IsNew = true,
                EditName = created.Name
            };
            child.TouchVisuals();

            parent.Children.Add(child);
            SelectNode(child);
        }

        [RelayCommand]
        public async Task DeactivateAsync(AccountTreeNode? node)
        {
            if (IsDenied(PermissionOperation.Delete)) return;
            var target = node ?? SelectedAccount;
            if (target == null || IsBusy || !target.IsActive) return;

            var answer = MessageBox.Show($"تعطيل الحساب {target.DisplayText}؟", "تأكيد",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;

            var error = await RunAsync(() => _accountService.DeactivateAsync(target.Id));
            if (error != null)
            {
                ShowError("تعذر تعطيل الحساب", error);
                return;
            }

            target.IsActive = false;
            target.TouchVisuals();
            if (!ShowInactive)
                ApplyFilter();
        }

        [RelayCommand]
        public async Task ReactivateAsync(AccountTreeNode? node)
        {
            if (IsDenied(PermissionOperation.Edit)) return;
            var target = node ?? SelectedAccount;
            if (target == null || IsBusy || target.IsActive) return;

            var error = await RunAsync(() => _accountService.ReactivateAsync(target.Id));
            if (error != null)
            {
                ShowError("تعذر إعادة تفعيل الحساب", error);
                return;
            }

            target.IsActive = true;
            target.TouchVisuals();
            MessageBox.Show("تمت إعادة تفعيل الحساب.", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        [RelayCommand]
        public async Task ViewBalanceAsync(AccountTreeNode? node)
        {
            var target = node ?? SelectedAccount;
            if (target == null) return;

            string? error = null;
            _loadingService.Show();
            try
            {
                var balance = await _accountService.GetBalanceAsync(target.Id);
                SelectedBalanceText = $"مدين: {balance.DebitBalance:N3} | دائن: {balance.CreditBalance:N3} | الصافي: {balance.NetBalance:N3}";
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            finally
            {
                _loadingService.Hide();
            }

            if (error != null)
                ShowError("تعذر تحميل الرصيد", error);
        }

        [RelayCommand]
        public Task OpenTransactionsAsync(AccountTreeNode? node)
        {
            var target = node ?? SelectedAccount;
            if (target == null)
                return Task.CompletedTask;

            try
            {
                var report = _serviceProvider.GetRequiredService<RaccoonWarehouse.Accounting.GeneralLedgerReport>();
                report.OpenForAccount(target.Id);
                report.Owner = System.Windows.Application.Current.MainWindow;
                report.Show();
                report.Activate();
            }
            catch (Exception ex)
            {
                ShowError("تعذر فتح الحركات", ex.Message);
            }

            return Task.CompletedTask;
        }

        /// <summary>
        /// Runs a service call behind the loading window; returns an error text or null.
        /// </summary>
        private async Task<string?> RunAsync(Func<Task> action)
        {
            IsBusy = true;
            _loadingService.Show();
            try
            {
                await action();
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
            finally
            {
                _loadingService.Hide();
                IsBusy = false;
            }
        }

        private static void ShowError(string title, string message)
        {
            MessageBox.Show($"{title}: {message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void ApplyFilter()
        {
            var term = SearchText?.Trim() ?? string.Empty;
            foreach (var root in RootAccounts)
                ApplyFilter(root, term);
        }

        private bool ApplyFilter(AccountTreeNode node, string term)
        {
            var anyChildVisible = false;
            foreach (var child in node.Children)
                anyChildVisible |= ApplyFilter(child, term);

            var activeOk = ShowInactive || node.IsActive;
            var matches = term.Length == 0
                          || node.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                          || (node.DisplayCode ?? string.Empty).Contains(term, StringComparison.Ordinal);

            node.IsVisible = (activeOk && matches) || anyChildVisible;
            if (term.Length > 0 && anyChildVisible)
                node.IsExpanded = true;

            return node.IsVisible;
        }

        private void SelectNode(AccountTreeNode node)
        {
            var path = FindPath(node.Id);
            if (path != null)
            {
                foreach (var item in path)
                {
                    item.IsVisible = true;
                    if (!ReferenceEquals(item, node))
                        item.IsExpanded = true;
                }
            }

            if (SelectedAccount != null && !ReferenceEquals(SelectedAccount, node))
                SelectedAccount.IsSelected = false;

            node.IsSelected = true;
            SelectedAccount = node;
        }

        private List<AccountTreeNode>? FindPath(int id)
        {
            var path = new List<AccountTreeNode>();
            foreach (var root in RootAccounts)
            {
                if (TryFindPath(root, id, path))
                    return path;
            }

            return null;
        }

        private static bool TryFindPath(AccountTreeNode node, int id, List<AccountTreeNode> path)
        {
            path.Add(node);
            if (node.Id == id)
                return true;

            foreach (var child in node.Children)
            {
                if (TryFindPath(child, id, path))
                    return true;
            }

            path.RemoveAt(path.Count - 1);
            return false;
        }

        private static IEnumerable<AccountTreeNode> Flatten(AccountTreeNode node)
        {
            yield return node;
            foreach (var child in node.Children.SelectMany(Flatten))
                yield return child;
        }

        private static AccountTreeNode MapNode(RaccoonWarehouse.Domain.Accounting.Accounts.DTOs.AccountTreeNodeDto dto)
        {
            var node = new AccountTreeNode
            {
                Id = dto.Id,
                Code = dto.Code ?? string.Empty,
                AccountCode = dto.Code,
                AccountLevel = dto.Level,
                AccountNature = dto.Nature,
                AccountCategory = dto.Category,
                Name = dto.Name,
                Description = dto.Description,
                IsPosting = dto.IsPosting,
                IsActive = dto.IsActive,
                AllowManualEntry = dto.AllowManualEntry,
                ParentAccountId = dto.ParentId,
                IsExpanded = false,
                IsEditing = false,
                IsNew = false,
                EditName = dto.Name
            };

            foreach (var child in dto.Children)
                node.Children.Add(MapNode(child));

            node.TouchVisuals();
            return node;
        }
    }
}
