using RaccoonWarehouse.Application.Service.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Permissions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RaccoonWarehouse.Permissions;

public sealed class UserAccessPreviewWindow : Window
{
    private static readonly Brush Dark = new SolidColorBrush(Color.FromRgb(0x1F, 0x2D, 0x3D));
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x5B, 0x6B, 0x7A));

    public UserAccessPreviewWindow(UserAccessPreviewDto preview)
    {
        Title = "معاينة صلاحيات المستخدم / User access preview";
        Width = 620; Height = 700; MinWidth = 480; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FlowDirection = FlowDirection.RightToLeft;
        Background = Brushes.White;

        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(Line(preview.UserName, 22, FontWeights.Bold, Dark, new Thickness(0)));
        panel.Children.Add(Line(preview.GroupNames.Count == 0
            ? "لا ينتمي إلى أي مجموعة نشطة."
            : "المجموعات: " + string.Join("، ", preview.GroupNames), 13, FontWeights.Normal, Muted, new Thickness(0, 4, 0, 0)));
        panel.Children.Add(Line("النتيجة النهائية من كل مجموعاته المحفوظة، كما تُطبَّق عند تسجيل دخوله. التعديلات غير المحفوظة لا تظهر هنا.",
            12, FontWeights.Normal, Muted, new Thickness(0, 4, 0, 12)));

        var areas = preview.Areas.ToDictionary(x => x.AreaKey, StringComparer.OrdinalIgnoreCase);
        var noAccess = new List<string>();
        foreach (var section in PermissionAreaRegistry.DisplayAreas.Where(x => x.ParentKey == null))
        {
            var level = areas.TryGetValue(section.Key, out var sectionAccess) ? sectionAccess.Level : PermissionLevel.None;
            if (level == PermissionLevel.None) { noAccess.Add(section.ArabicName); continue; }

            var role = PermissionHelpRegistry.Roles.First(x => x.Level == level);
            panel.Children.Add(Line($"{section.ArabicName} — {role.ArabicName}", 15, FontWeights.Bold, Dark, new Thickness(0, 10, 0, 2)));
            foreach (var screen in PermissionAreaRegistry.DisplayAreas.Where(x => x.ParentKey != null && x.Key.StartsWith(section.Key + ".", StringComparison.OrdinalIgnoreCase)))
            {
                IReadOnlyList<PermissionOperation> granted = areas.TryGetValue(screen.Key, out var access) ? access.Operations : Array.Empty<PermissionOperation>();
                var names = PermissionOperationRegistry.All.Where(x => granted.Contains(x.Operation)).Select(x => x.ArabicName).ToList();
                panel.Children.Add(Line(
                    names.Count == 0 ? $"• {screen.ArabicName}: بدون وصول" : $"• {screen.ArabicName}: {string.Join("، ", names)}",
                    13, FontWeights.Normal, names.Count == 0 ? Muted : Dark, new Thickness(12, 2, 0, 0)));
            }
        }
        if (noAccess.Count > 0)
            panel.Children.Add(Line("بدون وصول: " + string.Join("، ", noAccess), 13, FontWeights.Normal, Muted, new Thickness(0, 14, 0, 0)));

        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
    }

    private static TextBlock Line(string text, double size, FontWeight weight, Brush brush, Thickness margin)
        => new() { Text = text, FontSize = size, FontWeight = weight, Foreground = brush, Margin = margin, TextWrapping = TextWrapping.Wrap };
}
