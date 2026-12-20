using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Reports;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace RaccoonWarehouse.Helpers.Printing
{
    /// <summary>One column of a previewed table: where it came from, the header to print and whether it is shown.</summary>
    public sealed class PreviewColumn : INotifyPropertyChanged
    {
        private string _header;
        private bool _visible = true;

        public PreviewColumn(int sourceIndex, string header, Type dataType, string? format)
        {
            SourceIndex = sourceIndex;
            OriginalHeader = header;
            _header = header;
            DataType = dataType;
            Format = format;
        }

        public int SourceIndex { get; }
        public string OriginalHeader { get; }
        public Type DataType { get; }
        public string? Format { get; }
        public string FieldName => PreviewTable.FieldName(SourceIndex);
        public bool IsNumeric => PreviewTable.IsNumericType(DataType);

        public string Header
        {
            get => _header;
            set { if (_header == value) return; _header = value; OnChanged(); }
        }

        public bool Visible
        {
            get => _visible;
            set { if (_visible == value) return; _visible = value; OnChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>
    /// Editable in-memory copy of one <see cref="ReportSection"/>.
    /// Edits never reach the database or the window that built the report.
    /// </summary>
    public sealed class PreviewTable
    {
        public const string RowIdField = "__row";
        private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
        private readonly DataTable _original;

        public PreviewTable(ReportSection section)
        {
            Title = section.Title;
            Table = new DataTable();
            Table.Columns.Add(RowIdField, typeof(int));

            for (var c = 0; c < section.Headers.Count; c++)
            {
                var (type, format) = DetectType(section.Rows, c);
                Table.Columns.Add(FieldName(c), type);
                Columns.Add(new PreviewColumn(c, section.Headers[c], type, format));
            }

            var id = 0;
            foreach (var values in section.Rows)
            {
                var row = Table.NewRow();
                row[RowIdField] = id++;
                for (var c = 0; c < section.Headers.Count; c++)
                    row[FieldName(c)] = ToCell(c < values.Length ? values[c] : null, Table.Columns[FieldName(c)]!.DataType);
                Table.Rows.Add(row);
            }

            Table.AcceptChanges();
            _original = Table.Copy();
        }

        public string? Title { get; }
        public DataTable Table { get; }
        public ObservableCollection<PreviewColumn> Columns { get; } = new();
        public string DisplayName => string.IsNullOrWhiteSpace(Title) ? UiText.T("الجدول", "Table") : Title!;

        public static string FieldName(int index) => "c" + index;

        public static bool IsNumericType(Type type)
            => type == typeof(decimal) || type == typeof(double) || type == typeof(int) || type == typeof(long);

        /// <summary>True when the cell differs from the value the report window produced.</summary>
        public bool Differs(int rowId, string field, object? current)
        {
            if (rowId < 0 || rowId >= _original.Rows.Count)
                return false;
            return !Equals(Normalize(_original.Rows[rowId][field]), Normalize(current));
        }

        /// <summary>True when any value was changed or any row was deleted.</summary>
        public bool HasValueEdits
        {
            get
            {
                foreach (DataRow row in Table.Rows)
                {
                    if (row.RowState == DataRowState.Deleted)
                        return true;
                    if (row.RowState != DataRowState.Modified)
                        continue;
                    var id = (int)row[RowIdField];
                    if (Columns.Any(c => Differs(id, c.FieldName, row[c.FieldName])))
                        return true;
                }
                return false;
            }
        }

        /// <summary>Numeric columns whose total no longer matches the original total.</summary>
        public IEnumerable<string> TotalDifferences()
        {
            foreach (var column in Columns.Where(x => x.IsNumeric))
            {
                var before = Sum(_original.Rows.Cast<DataRow>(), column.FieldName);
                var after = Sum(Table.Rows.Cast<DataRow>().Where(r => r.RowState != DataRowState.Deleted), column.FieldName);
                if (before != after)
                    yield return $"{column.Header}: {before.ToString("N3", En)} ← {after.ToString("N3", En)}";
            }
        }

        public void Reset()
        {
            Table.RejectChanges();
            Table.DefaultView.Sort = string.Empty;
            ResetLayout();
        }

        /// <summary>The current column layout (order, titles, visibility) for saving.</summary>
        public List<PreviewColumnLayout> CurrentLayout()
            => Columns.Select(x => new PreviewColumnLayout { Original = x.OriginalHeader, Header = x.Header, Visible = x.Visible }).ToList();

        /// <summary>Applies a saved layout. Columns are matched by original header; unknown ones keep their place after the saved ones.</summary>
        public void ApplyLayout(IReadOnlyList<PreviewColumnLayout> layout)
        {
            var used = new HashSet<PreviewColumn>();
            var position = 0;
            foreach (var saved in layout)
            {
                var column = Columns.FirstOrDefault(x => !used.Contains(x) && x.OriginalHeader == saved.Original);
                if (column == null)
                    continue;
                used.Add(column);
                column.Header = string.IsNullOrWhiteSpace(saved.Header) ? column.OriginalHeader : saved.Header;
                column.Visible = saved.Visible;
                Columns.Move(Columns.IndexOf(column), position++);
            }
        }

        /// <summary>Back to the report's own columns: original titles, all visible, original order.</summary>
        public void ResetLayout()
        {
            var ordered = Columns.OrderBy(x => x.SourceIndex).ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].Header = ordered[i].OriginalHeader;
                ordered[i].Visible = true;
                Columns.Move(Columns.IndexOf(ordered[i]), i);
            }
        }

        /// <summary>The section as it should be printed: visible columns in the chosen order, rows in the grid's sort order.</summary>
        public ReportSection ToSection()
        {
            var visible = Columns.Where(x => x.Visible).ToList();
            var section = new ReportSection { Title = Title };
            section.Headers.AddRange(visible.Select(x => x.Header));
            foreach (DataRowView view in Table.DefaultView)
                section.Rows.Add(visible.Select(x => FromCell(view[x.FieldName])).ToArray());
            return section;
        }

        private static decimal Sum(IEnumerable<DataRow> rows, string field)
            => rows.Select(r => r[field]).Where(v => v != DBNull.Value).Sum(v => Convert.ToDecimal(v, En));

        private static object? Normalize(object? value) => value == DBNull.Value ? null : value;

        private static object? FromCell(object? value) => value == DBNull.Value ? null : value;

        private static object ToCell(object? value, Type type)
        {
            if (value == null)
                return DBNull.Value;
            if (type == typeof(string))
                return value as string ?? AccountingReportExporter.FormatValue(value);
            return Convert.ChangeType(value, type, En);
        }

        /// <summary>Keeps numbers and dates typed so they stay numbers/dates in Excel; anything mixed becomes text.</summary>
        private static (Type Type, string? Format) DetectType(List<object?[]> rows, int column)
        {
            var values = rows.Where(r => column < r.Length && r[column] != null).Select(r => r[column]!).ToList();
            if (values.Count == 0)
                return (typeof(string), null);

            if (values.All(v => v is int))
                return (typeof(int), null);
            if (values.All(v => v is int || v is long))
                return (typeof(long), null);
            if (values.All(v => v is decimal || v is int || v is long))
                return (typeof(decimal), "#,##0.000");
            if (values.All(v => v is double || v is float || v is int || v is long))
                return (typeof(double), "#,##0.000");
            if (values.All(v => v is DateTime))
            {
                var dateOnly = values.Cast<DateTime>().All(d => d.TimeOfDay == TimeSpan.Zero);
                return (typeof(DateTime), dateOnly ? "dd/MM/yyyy" : "dd/MM/yyyy hh:mm tt");
            }

            return (typeof(string), null);
        }
    }
}
