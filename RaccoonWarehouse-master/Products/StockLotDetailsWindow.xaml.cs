using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;

namespace RaccoonWarehouse.Products
{
    // Read-only view of one stock lot, opened by double-clicking a lot in the product card.
    public partial class StockLotDetailsWindow : Window
    {
        public sealed class LotDetails
        {
            public int StockLotId { get; set; }
            public string ProductName { get; set; } = string.Empty;
            public string UnitName { get; set; } = "-";
            public string StatusLabel { get; set; } = "-";
            public decimal OriginalQuantity { get; set; }
            public decimal RemainingQuantity { get; set; }
            public decimal PurchasePrice { get; set; }
            public decimal SalePrice { get; set; }
            public DateTime? ExpiryDate { get; set; }
            public DateTime CreatedDate { get; set; }
            public string? SourceTypeLabel { get; set; }
            public string? SourceReference { get; set; }
            public string? SourceReferenceType { get; set; }
            public int? SourceReferenceId { get; set; }
        }

        private static readonly CultureInfo NumberCulture = CultureInfo.InvariantCulture;
        private readonly LotDetails _details;
        private readonly SourceDocumentNavigationService _navigationService;

        public StockLotDetailsWindow(LotDetails details, SourceDocumentNavigationService navigationService)
        {
            _details = details;
            _navigationService = navigationService;

            InitializeComponent();
            UiText.ApplyWindow(this);

            TitleText.Text = $"{UiText.T("الدفعة", "Lot")} #{details.StockLotId}";
            ProductNameText.Text = details.ProductName;
            UnitText.Text = string.IsNullOrWhiteSpace(details.UnitName) ? "-" : details.UnitName;
            StatusText.Text = details.StatusLabel;
            OriginalQuantityText.Text = details.OriginalQuantity.ToString("0.###", NumberCulture);
            RemainingQuantityText.Text = details.RemainingQuantity.ToString("0.###", NumberCulture);
            PurchasePriceText.Text = details.PurchasePrice.ToString("0.000", NumberCulture);
            SalePriceText.Text = details.SalePrice.ToString("0.000", NumberCulture);
            ExpiryDateText.Text = details.ExpiryDate?.ToString("dd/MM/yyyy", NumberCulture) ?? "-";
            CreatedDateText.Text = details.CreatedDate == default
                ? "-"
                : details.CreatedDate.ToString("dd/MM/yyyy hh:mm tt", CultureInfo.GetCultureInfo("en-US"));

            var sourceParts = new[] { details.SourceTypeLabel, details.SourceReference };
            var sourceText = string.Join(" - ", Array.FindAll(sourceParts, part => !string.IsNullOrWhiteSpace(part) && part != "-"));
            SourceText.Text = string.IsNullOrWhiteSpace(sourceText) ? "-" : sourceText;
            OpenSourceButton.Visibility = !string.IsNullOrWhiteSpace(details.SourceReferenceType) && details.SourceReferenceId > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private async void OpenSourceButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await _navigationService.OpenSourceDocument(_details.SourceReferenceType, _details.SourceReferenceId);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر فتح المستند", "Could not open the document")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape)
                return;

            Close();
            e.Handled = true;
        }
    }
}
