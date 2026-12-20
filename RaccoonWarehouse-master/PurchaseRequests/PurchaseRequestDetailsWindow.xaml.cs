using RaccoonWarehouse.Application.Service.PurchaseRequests;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.PurchaseRequests.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using PurchasingText = RaccoonWarehouse.Localization.PurchasingText;

namespace RaccoonWarehouse.PurchaseRequests;

public partial class PurchaseRequestDetailsWindow : Window
{
    private readonly IPurchaseRequestService _service;
    private readonly ILoadingService _loading;
    private int _requestId;
    private PurchaseRequestReadDto? _request;

    public PurchaseRequestDetailsWindow(IPurchaseRequestService service, ILoadingService loading)
    {
        _service = service;
        _loading = loading;
        
        InitializeComponent();
        UiText.ApplyWindow(this);
    }

    public void Initialize(int requestId) => _requestId = requestId;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_requestId <= 0)
        {
            MessageBox.Show(UiText.T("يلزم طلب شراء صحيح.", "A valid purchase request is required."), UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
            return;
        }

        _loading.Show();
        try
        {
            var result = await _service.GetByIdAsync(_requestId);
            if (!result.Success || result.Data == null)
            {
                MessageBox.Show(PurchasingText.Message(result.Message), UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                Close();
                return;
            }

            var request = result.Data;
            _request=request;
            SummaryText.Text = $"{request.RequestNumber} | {PurchasingText.Label(request.Status)}";
            RequestNumberText.Text = request.RequestNumber;
            StatusText.Text = PurchasingText.Label(request.Status);
            CategoryText.Text = PurchasingText.Label(request.Category);
            RequestDateText.Text = request.RequestDate.ToString("dd/MM/yyyy");
            RequesterText.Text = ValueOrDash(request.RequesterName);
            SubmittedText.Text = PersonAndDate(request.SubmittedByName ?? request.SubmittedBy?.ToString(), request.SubmittedDate);
            ApprovedText.Text = PersonAndDate(request.ApprovedByName ?? request.ApprovedBy?.ToString(), request.ApprovedDate);
            RejectedText.Text = PersonAndDate(request.RejectedByName ?? request.RejectedBy?.ToString(), request.RejectedDate);
            DepartmentText.Text = ValueOrDash(request.Department);
            PriorityText.Text = PurchasingText.Label(request.Priority);
            NotesText.Text = JoinNotes(request.Notes, request.RejectionReason);
            ReviewNotesText.Text = ValueOrDash(request.ReviewNotes);
            LinesGrid.ItemsSource = request.Lines ?? new List<PurchaseRequestLineWriteDto>();
            TotalAmountText.Text = request.TotalAmount.ToString("N3");
            ApprovedTotalText.Text = request.ApprovedTotalAmount.ToString("N3");
        }
        catch (Exception ex)
        {
            MessageBox.Show(UiText.T($"تعذر تحميل تفاصيل طلب الشراء: {ex.Message}", $"Could not load purchase request details: {ex.Message}"), UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
        finally
        {
            _loading.Hide();
        }
    }

    private async void Print_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result=await _service.GetByIdAsync(_requestId);
            if(!result.Success || result.Data==null)throw new InvalidOperationException(PurchasingText.Message(result.Message));
            _request=result.Data;
            RaccoonWarehouse.Helpers.Pdf.DocumentPrintRuntime.Preview(
                RaccoonWarehouse.Helpers.Pdf.PurchasingDocument.Request(_request,
                    RaccoonWarehouse.Helpers.Pdf.DocumentPrintRuntime.Branding(branchId:_request.BranchId)),this);
        }
        catch(Exception ex){MessageBox.Show(UiText.T("تعذرت المعاينة: ","Preview failed: ")+ex.Message);}
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static string ValueOrDash(string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value;

    private static string PersonAndDate(string? person, DateTime? date)
    {
        var personText = ValueOrDash(person);
        return date.HasValue ? $"{personText} | {date.Value.ToString("dd/MM/yyyy hh:mm tt", System.Globalization.CultureInfo.InvariantCulture)}" : personText;
    }

    private static string JoinNotes(string? notes, string? rejectionReason)
    {
        var values = new[] { notes, rejectionReason }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!.Trim())
            .ToList();
        return values.Count == 0 ? "-" : string.Join(" | ", values);
    }
}
