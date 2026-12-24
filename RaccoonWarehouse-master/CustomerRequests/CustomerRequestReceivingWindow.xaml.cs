using RaccoonWarehouse.Application.Service.CustomerRequests;
using RaccoonWarehouse.Domain.CustomerRequests;
using System.Windows;

namespace RaccoonWarehouse.CustomerRequests;

public partial class CustomerRequestReceivingWindow : Window
{
    private readonly ICustomerRequestService _service;
    private CustomerRequestDto? _request;
    public List<ReceivingLine> Lines { get; } = new();

    public CustomerRequestReceivingWindow(ICustomerRequestService service)
    {
        _service = service;
        InitializeComponent();
        DataContext = this;
    }

    public void Initialize(CustomerRequestDto request)
    {
        _request = request;
        TitleText.Text = RaccoonWarehouse.Helpers.Localization.UiText.T("استلام الطلب ", "Receiving request ") + $"{request.RequestNumber}  •  {request.CustomerName}";
        Lines.Clear();
        Lines.AddRange(request.Lines.Select(x => new ReceivingLine(x.Id, x.ItemName, x.UnitName, x.Quantity, x.ReceivedQuantity)));
        StatusCombo.SelectedIndex = (int)request.ReceivingStatus;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_request == null) return;
        if (StatusCombo.SelectedItem is not System.Windows.Controls.ComboBoxItem item || !int.TryParse(item.Tag?.ToString(), out var status)) return;
        var quantities = Lines.ToDictionary(x => x.Id, x => x.ReceivedQuantity);
        var result = await _service.UpdateReceivingAsync(_request.Id, (CustomerRequestReceivingStatus)status, quantities);
        MessageBox.Show(this,
            result.Success ? RaccoonWarehouse.Helpers.Localization.UiText.T("تم تحديث حالة الاستلام.", "The receiving status was updated.")
                : string.IsNullOrWhiteSpace(result.Message) ? RaccoonWarehouse.Helpers.Localization.UiText.T("تعذر تحديث الاستلام.", "The receiving status could not be updated.") : result.Message,
            RaccoonWarehouse.Helpers.Localization.UiText.T("استلام طلب العميل", "Customer request receiving"),
            MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
        if (result.Success) DialogResult = true;
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    public sealed class ReceivingLine : System.ComponentModel.INotifyPropertyChanged
    {
        private decimal _receivedQuantity;
        public int Id { get; }
        public string ItemName { get; }
        public string? UnitName { get; }
        public decimal Quantity { get; }
        public decimal ReceivedQuantity
        {
            get => _receivedQuantity;
            set
            {
                if (_receivedQuantity == value) return;
                _receivedQuantity = value;
                PropertyChanged?.Invoke(this, new(nameof(ReceivedQuantity)));
                PropertyChanged?.Invoke(this, new(nameof(Remaining)));
            }
        }
        public decimal Remaining => Math.Max(0m, Quantity - ReceivedQuantity);
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public ReceivingLine(int id, string itemName, string? unitName, decimal quantity, decimal receivedQuantity) => (Id, ItemName, UnitName, Quantity, ReceivedQuantity) = (id, itemName, unitName, quantity, receivedQuantity);
    }
}
