using RaccoonWarehouse.Application.Service.Modules;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Employees;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Windows;

namespace RaccoonWarehouse.Navigation.Modules;

public sealed class HrDashboardActionHandler : IDashboardActionHandler
{
    private readonly IModuleStateStore _state;
    private readonly IPermissionService _permissions;

    public HrDashboardActionHandler(IModuleStateStore state, IPermissionService permissions)
    {
        _state = state;
        _permissions = permissions;
    }

    public bool CanHandle(string actionKey) => actionKey is "HR.Dashboard" or "HR.Attendance" or "HR.Leaves" or "HR.Payroll" or "HR.Reports"
        || HrReportKeys.IsHrReport(actionKey);

    public Task ExecuteAsync(string actionKey, DashboardActionContext context)
    {
        if (!_state.IsEnabled(ModuleStateStore.HrModuleKey) || !_state.IsEnabled(ModuleStateStore.EmployeesModuleKey))
        {
            MessageBox.Show(UiText.T("وحدة الموارد البشرية غير مفعلة.", "HR module is disabled."));
            return Task.CompletedTask;
        }

        if (!_permissions.HasPermission("HR", PermissionLevel.View))
        {
            MessageBox.Show(UiText.T("لا تملك صلاحية الوصول إلى هذه المنطقة.", "You do not have permission to access this area."));
            return Task.CompletedTask;
        }

        switch (actionKey)
        {
            case "HR.Attendance": WindowManager.Show<HrAttendanceWindow>(WindowSizeType.LargeRectangle); break;
            case "HR.Leaves": WindowManager.Show<HrLeaveManagementWindow>(WindowSizeType.LargeRectangle); break;
            case "HR.Payroll": WindowManager.Show<HrPayrollWindow>(WindowSizeType.LargeRectangle); break;
            case "HR.Reports": WindowManager.Show<HrReportsWindow>(WindowSizeType.LargeRectangle, w => w.ShowSingleReport(null)); break;
            case HrReportKeys.Attendance: OpenReport(context, HrReportsWindow.AttendanceReport); break;
            case HrReportKeys.Absence: OpenReport(context, HrReportsWindow.AbsenceReport); break;
            case HrReportKeys.Leaves: OpenReport(context, HrReportsWindow.LeavesReport); break;
            case HrReportKeys.Sessions: OpenReport(context, HrReportsWindow.SessionsReport); break;
            default: WindowManager.Show<HrDashboardWindow>(WindowSizeType.FullScreen); break;
        }

        return Task.CompletedTask;
    }

    private static void OpenReport(DashboardActionContext context, string report)
        => context.OpenReportWindow(() => WindowManager.Show<HrReportsWindow>(WindowSizeType.LargeRectangle, w => w.ShowSingleReport(report)));
}
