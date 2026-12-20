using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Pdf;
using RaccoonWarehouse.Helpers.Reports;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RaccoonWarehouse.Helpers.Printing
{
    public enum PreviewAction { Print, Pdf, Excel }

    /// <summary>
    /// Shared preview for every <see cref="ReportData"/>: shows the printed pages, lets the user
    /// hide/rename/reorder columns, sort, edit or delete rows, checks totals, then prints or exports.
    /// </summary>
    public partial class PrintPreviewWindow : Window
    {
        private static readonly Brush OkBack = Frozen("#E8F7EF"), OkText = Frozen("#166534");
        private static readonly Brush WarnBack = Frozen("#FFF4E5"), WarnText = Frozen("#9A3412");

        private readonly ReportData? _source;
        private readonly DocumentBranding? _branding;
        private readonly IReportDocument? _fixedDocument;   // document mode
        private const string EditValuesArea = "Settings.PrintPreviewEditing";
        private readonly bool _canEditValues;
        private readonly int _userId;
        private bool _landscape = true;
        private readonly List<PreviewTable> _tables;
        private readonly ObservableCollection<BitmapSource> _pages = new();
        private readonly Dictionary<PreviewColumn, DataGridColumn> _gridColumns = new();
        private readonly PreviewAction _initial;
        private PreviewTable? _current;
        private bool _pagesDirty = true;
        private int _renderVersion;

        public PrintPreviewWindow(ReportData report, DocumentBranding branding, PreviewAction initial)
        {
            InitializeComponent();
            _source = report;
            _branding = branding;
            _initial = initial;
            _tables = report.Sections.Where(x => x.Headers.Count > 0).Select(x => new PreviewTable(x)).ToList();

            // The user's saved layout for this report (columns, titles, order).
            _userId = CurrentUserId();
            ApplySavedLayouts();

            // Editing values / deleting rows needs a permission; hiding, renaming, ordering and sorting are always allowed.
            _canEditValues = CanEditValues();
            EditGrid.IsReadOnly = !_canEditValues;
            EditGrid.CanUserDeleteRows = _canEditValues;
            EditLockText.Visibility = _canEditValues ? Visibility.Collapsed : Visibility.Visible;

            foreach (var table in _tables)
            {
                table.Table.ColumnChanged += (_, _) => OnDataChanged();
                table.Table.RowDeleted += (_, _) => OnDataChanged();
                foreach (var column in table.Columns)
                    column.PropertyChanged += (_, _) => OnLayoutChanged();
            }

            PagesList.ItemsSource = _pages;
            SectionCombo.ItemsSource = _tables;
            SectionCombo.Visibility = _tables.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

            UiText.ApplyWindow(this);
            TitleText.Text = UiText.T("معاينة: ", "Preview: ") + UiText.Translate(report.Title);
            HighlightButton(initial);
            if (_tables.Count > 0)
                SectionCombo.SelectedIndex = 0;
            UpdateStatus();
        }

        /// <summary>
        /// Document mode: a finished document (invoice, voucher, order...) shown exactly as designed.
        /// Values are locked: no table tab, no Excel, no edits — only Print and PDF.
        /// </summary>
        public PrintPreviewWindow(IReportDocument document)
        {
            InitializeComponent();
            _fixedDocument = document;
            _tables = new List<PreviewTable>();
            _initial = PreviewAction.Print;
            _landscape = false;

            PagesList.ItemsSource = _pages;
            TableTab.Visibility = Visibility.Collapsed;
            ExcelBtn.Visibility = Visibility.Collapsed;
            ResetBtn.Visibility = Visibility.Collapsed;
            CheckBorder.Visibility = Visibility.Collapsed;

            UiText.ApplyWindow(this);
            var title = document.GetMetadata()?.Title;
            TitleText.Text = UiText.T("معاينة: ", "Preview: ") + (string.IsNullOrWhiteSpace(title) ? document.FileName : title);
            HighlightButton(PreviewAction.Print);
        }

        /// <summary>Opens a finished document in document mode over <paramref name="owner"/>.</summary>
        public static void OpenDocument(IReportDocument document, Window owner)
        {
            var window = new PrintPreviewWindow(document) { Owner = owner };
            window.ShowDialog();
        }

        /// <summary>Opens the preview as a dialog over <paramref name="owner"/>.</summary>
        public static void Open(ReportData report, Window owner, PreviewAction initial)
        {
            var window = new PrintPreviewWindow(report, DocumentPrintRuntime.Branding(), initial) { Owner = owner };
            window.ShowDialog();
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            Tabs.SelectedItem = _initial == PreviewAction.Excel ? TableTab : PagesTab;
            if (Tabs.SelectedItem == PagesTab)
                _ = RenderPagesAsync();
        }

        // ---------- table tab ----------

        private void SectionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SectionCombo.SelectedItem is PreviewTable table)
                BindTable(table);
        }

        private void BindTable(PreviewTable table)
        {
            CommitGridEdit();
            _current = table;
            _gridColumns.Clear();
            EditGrid.Columns.Clear();

            foreach (var column in table.Columns)
            {
                var binding = new Binding(column.FieldName)
                {
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
                    ValidatesOnExceptions = true,
                    StringFormat = column.Format,
                    ConverterCulture = CultureInfo.GetCultureInfo("en-US")
                };

                var cellStyle = new Style(typeof(DataGridCell), EditGrid.CellStyle);
                var background = new MultiBinding { Converter = new EditedCellConverter(table, column.FieldName) };
                background.Bindings.Add(new Binding(column.FieldName));
                background.Bindings.Add(new Binding(PreviewTable.RowIdField));
                cellStyle.Setters.Add(new Setter(BackgroundProperty, background));

                var gridColumn = new DataGridTextColumn
                {
                    Header = column.Header,
                    Binding = binding,
                    CellStyle = cellStyle,
                    SortMemberPath = column.FieldName
                };
                _gridColumns[column] = gridColumn;
                EditGrid.Columns.Add(gridColumn);
            }

            EditGrid.ItemsSource = table.Table.DefaultView;
            ColumnsList.ItemsSource = table.Columns;
            SyncGridColumns();
        }

        private void SyncGridColumns()
        {
            if (_current == null)
                return;
            for (var i = 0; i < _current.Columns.Count; i++)
            {
                var column = _current.Columns[i];
                if (!_gridColumns.TryGetValue(column, out var gridColumn))
                    continue;
                gridColumn.Header = column.Header;
                gridColumn.Visibility = column.Visible ? Visibility.Visible : Visibility.Collapsed;
                gridColumn.DisplayIndex = i;
            }
        }

        private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveColumn(sender, -1);
        private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveColumn(sender, +1);

        private void MoveColumn(object sender, int step)
        {
            if (_current == null || (sender as FrameworkElement)?.Tag is not PreviewColumn column)
                return;
            var index = _current.Columns.IndexOf(column);
            var target = index + step;
            if (index < 0 || target < 0 || target >= _current.Columns.Count)
                return;
            _current.Columns.Move(index, target);
            OnLayoutChanged();
        }

        private void OnLayoutChanged()
        {
            _pagesDirty = true;
            SyncGridColumns();
        }

        private void OnDataChanged()
        {
            _pagesDirty = true;
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            var differences = _tables.SelectMany(t => t.TotalDifferences()).ToList();
            var edited = _tables.Any(t => t.HasValueEdits);

            if (differences.Count > 0)
            {
                CheckBorder.Background = WarnBack;
                CheckText.Foreground = WarnText;
                CheckText.Text = UiText.T("تنبيه: المجاميع تغيّرت عن الأصل — ", "Warning: totals differ from the original — ")
                                 + string.Join("   |   ", differences);
            }
            else
            {
                CheckBorder.Background = OkBack;
                CheckText.Foreground = OkText;
                CheckText.Text = edited
                    ? UiText.T("تم تعديل قيم، والمجاميع ما زالت مطابقة للأصل.", "Values were edited; totals still match the original.")
                    : UiText.T("لا توجد تعديلات على القيم. البيانات مطابقة للنظام.", "No value edits. Data matches the system.");
            }
        }

        // ---------- pages tab ----------

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || !ReferenceEquals(e.OriginalSource, Tabs))
                return;
            if (Tabs.SelectedItem == PagesTab)
                _ = RenderPagesAsync();
        }

        private async Task RenderPagesAsync()
        {
            if (!_pagesDirty)
                return;
            _pagesDirty = false;
            var version = ++_renderVersion;
            CommitGridEdit();

            var document = CurrentDocument();
            LoadingText.Visibility = Visibility.Visible;
            try
            {
                var pages = await Task.Run(() => PagePrinter.RenderPages(document, 110));
                if (version != _renderVersion)
                    return;
                _pages.Clear();
                foreach (var png in pages)
                    _pages.Add(PagePrinter.ToBitmap(png));
                if (_fixedDocument != null && _pages.Count > 0)
                    _landscape = _pages[0].PixelWidth > _pages[0].PixelHeight;
                PageCountText.Text = UiText.T($"عدد الصفحات: {_pages.Count}", $"Pages: {_pages.Count}");
            }
            catch (Exception ex)
            {
                _pagesDirty = true;
                ShowError(ex.Message);
            }
            finally
            {
                if (version == _renderVersion)
                    LoadingText.Visibility = Visibility.Collapsed;
            }
        }

        // ---------- actions ----------

        private void PrintBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_fixedDocument != null)
            {
                try { PagePrinter.Print(_fixedDocument, _fixedDocument.FileName, _landscape); }
                catch (Exception ex) { ShowError(ex.Message); }
                return;
            }
            if (!TryBuild(out var report))
                return;
            try { PagePrinter.Print(new TabularReportDocument(report, _branding!), report.Title, landscape: true); }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void PdfBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_fixedDocument != null)
            {
                try { ReportPrintService.ExportPdf(_fixedDocument, this); }
                catch (Exception ex) { ShowError(ex.Message); }
                return;
            }
            if (!TryBuild(out var report))
                return;
            try { ReportPrintService.ExportPdf(new TabularReportDocument(report, _branding!), this); }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void ExcelBtn_Click(object sender, RoutedEventArgs e)
        {
            if (TryBuild(out var report))
                AccountingReportExporter.ExportExcel(report, this);
        }

        private void ResetBtn_Click(object sender, RoutedEventArgs e)
        {
            CommitGridEdit();
            foreach (var table in _tables)
                table.Reset();
            ApplySavedLayouts();
            if (_current != null)
                BindTable(_current);
            _pagesDirty = true;
            UpdateStatus();
            if (Tabs.SelectedItem == PagesTab)
                _ = RenderPagesAsync();
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        // ---------- saved layouts ----------

        private void SaveLayoutBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                for (var i = 0; i < _tables.Count; i++)
                    PreviewLayoutStore.Set(_userId, LayoutKey(i), _tables[i].CurrentLayout());
                MessageBox.Show(this, UiText.T("تم حفظ ترتيب الأعمدة، وسيُستخدم تلقائياً في المرة القادمة لهذا التقرير.",
                        "Column layout saved. It will be used automatically next time for this report."),
                    UiText.T("تم الحفظ", "Saved"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void ClearLayoutBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                CommitGridEdit();
                for (var i = 0; i < _tables.Count; i++)
                {
                    PreviewLayoutStore.Set(_userId, LayoutKey(i), null);
                    _tables[i].ResetLayout();
                }
                if (_current != null)
                    BindTable(_current);
                _pagesDirty = true;
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void ApplySavedLayouts()
        {
            for (var i = 0; i < _tables.Count; i++)
                if (PreviewLayoutStore.Get(_userId, LayoutKey(i)) is { Count: > 0 } saved)
                    _tables[i].ApplyLayout(saved);
        }

        private string LayoutKey(int index) => PreviewLayoutStore.KeyFor(_source?.FileName, index, _tables[index].Title);

        private static int CurrentUserId()
        {
            try
            {
                return ((App)System.Windows.Application.Current).ServiceProvider
                    .GetRequiredService<RaccoonWarehouse.Application.Service.Users.IUserSession>().CurrentUserId ?? 0;
            }
            catch (Exception) { return 0; }
        }

        private static bool CanEditValues()
        {
            try
            {
                return ((App)System.Windows.Application.Current).ServiceProvider
                    .GetRequiredService<RaccoonWarehouse.Core.Permissions.IPermissionService>()
                    .Can(EditValuesArea, RaccoonWarehouse.Domain.Enums.PermissionOperation.Edit);
            }
            catch (Exception) { return false; }
        }

        // ---------- helpers ----------

        private bool TryBuild(out ReportData report)
        {
            CommitGridEdit();
            report = BuildEditedReport();
            if (report.Sections.All(s => s.Headers.Count == 0))
            {
                MessageBox.Show(this, UiText.T("كل الأعمدة مخفية. أظهر عموداً واحداً على الأقل.", "All columns are hidden. Show at least one column."),
                    UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }
            return true;
        }

        private IReportDocument CurrentDocument()
            => _fixedDocument ?? new TabularReportDocument(BuildEditedReport(), _branding!);

        private ReportData BuildEditedReport()
        {
            var report = new ReportData { Title = _source!.Title, FileName = _source.FileName };
            report.Info.AddRange(_source.Info);
            if (_tables.Any(t => t.HasValueEdits))
                report.AddInfo(UiText.T("ملاحظة", "Note"), UiText.T("نسخة معدّلة يدوياً قبل التصدير", "Manually edited copy"));
            foreach (var table in _tables)
                report.Sections.Add(table.ToSection());
            return report;
        }

        private void CommitGridEdit()
        {
            EditGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            EditGrid.CommitEdit(DataGridEditingUnit.Row, true);
        }

        private void HighlightButton(PreviewAction action)
        {
            var primary = (Style)FindResource("Doc.PrimaryButton");
            var secondary = (Style)FindResource("Doc.SecondaryButton");
            PrintBtn.Style = action == PreviewAction.Print ? primary : secondary;
            PdfBtn.Style = action == PreviewAction.Pdf ? primary : secondary;
            ExcelBtn.Style = action == PreviewAction.Excel ? primary : secondary;
            (action switch { PreviewAction.Pdf => PdfBtn, PreviewAction.Excel => ExcelBtn, _ => PrintBtn }).IsDefault = true;
        }

        private void ShowError(string message)
            => MessageBox.Show(this, UiText.T("تعذر تنفيذ العملية: ", "Operation failed: ") + message,
                UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);

        private static Brush Frozen(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
            brush.Freeze();
            return brush;
        }

        /// <summary>Paints a cell yellow when its value differs from what the report produced.</summary>
        private sealed class EditedCellConverter : IMultiValueConverter
        {
            private static readonly Brush EditedBrush = Frozen("#FFF1B8");
            private readonly PreviewTable _table;
            private readonly string _field;

            public EditedCellConverter(PreviewTable table, string field)
            {
                _table = table;
                _field = field;
            }

            public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
            {
                if (values.Length < 2 || values[1] is not int rowId)
                    return DependencyProperty.UnsetValue;
                return _table.Differs(rowId, _field, values[0]) ? EditedBrush : DependencyProperty.UnsetValue;
            }

            public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
                => throw new NotSupportedException();
        }
    }
}
