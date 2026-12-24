using RaccoonWarehouse.Application.Service.Insurance;
using RaccoonWarehouse.Domain.Insurance;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RaccoonWarehouse.Insurance;

public sealed class PosInsuranceDetailsWindow : Window
{
    private readonly IInsuranceManagementService _service;
    private readonly decimal _total;
    private readonly ComboBox _company = new() { IsEditable = true, IsTextSearchEnabled = false, StaysOpenOnEdit = true };
    private readonly ComboBox _customer = new() { IsEditable = true, IsTextSearchEnabled = false, StaysOpenOnEdit = true };
    private readonly TextBox _phone = new();
    private readonly TextBox _member = new();
    private readonly TextBox _policy = new();
    private readonly TextBox _percent = new();
    private readonly TextBlock _contract = new();
    private readonly TextBlock _summary = new() { FontSize = 18, TextWrapping = TextWrapping.Wrap };
    private readonly Button _apply;
    private readonly PosInsuranceBillingDto? _original;
    private bool _busy;
    public PosInsuranceBillingDto? Details { get; private set; }
    public bool Removed { get; private set; }

    public PosInsuranceDetailsWindow(IInsuranceManagementService service, IEnumerable<UserReadDto> customers,
        decimal total, PosInsuranceBillingDto? current, int? customerId)
    {

        _service = service; _total = total; _original = current;
        Title = UiText.T("بيانات التأمين", "Insurance details");
        Width = 900; Height = 730; MinWidth = 720; MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = InsuranceUi.Background; FlowDirection = UiText.CurrentFlowDirection;
        SetResourceReference(FlowDirectionProperty, "CurrentFlowDirection");
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        _apply = InsuranceUi.Button(UiText.T("تطبيق التأمين", "Apply insurance"), true);
        _apply.IsEnabled = false; _apply.Click += Apply;
        var remove = InsuranceUi.Button(UiText.T("إزالة التأمين", "Remove insurance"));
        remove.IsEnabled = current != null; remove.Click += (_,_) => { Removed = true; DialogResult = true; };
        var cancel = InsuranceUi.Button(UiText.T("إلغاء", "Cancel")); cancel.Click += (_,_) => DialogResult = false;
        actions.Children.Add(_apply); actions.Children.Add(remove); actions.Children.Add(cancel);
        var fields = new Grid(); fields.ColumnDefinitions.Add(new()); fields.ColumnDefinitions.Add(new());
        for (var i=0;i<5;i++) fields.RowDefinitions.Add(new() { Height = GridLength.Auto });
        void Field(int row, int column, string label, FrameworkElement input)
        {
            var panel = new StackPanel { Margin = new Thickness(6,0,6,14) };
            panel.Children.Add(InsuranceUi.Label(label));
            InsuranceUi.StyleInput(input); panel.Children.Add(input); Grid.SetRow(panel,row); Grid.SetColumn(panel,column); fields.Children.Add(panel);
        }
        Field(0,0,UiText.T("اسم المريض *", "Patient name *"),_customer);
        Field(0,1,UiText.T("الهاتف", "Phone"),_phone);
        Field(1,0,UiText.T("شركة التأمين *", "Insurance company *"),_company);
        Field(1,1,UiText.T("رقم العضوية *", "Member number *"),_member);
        Field(2,0,UiText.T("رقم البوليصة", "Policy number"),_policy);
        Field(2,1,UiText.T("نسبة خصم العميل (%) *", "Customer discount (%) *"),_percent);
        Field(3,0,UiText.T("الخصم التعاقدي للشركة (%)", "Company contractual discount (%)"),_contract);
        var summaryCard = InsuranceUi.Card(_summary, "Doc.TotalsCard"); Grid.SetRow(summaryCard,4); Grid.SetColumnSpan(summaryCard,2); fields.Children.Add(summaryCard);
        Content = InsuranceUi.Shell(Title,
            UiText.T("أدخل بيانات المريض واختر شركة التأمين", "Enter patient details and select the insurance company"),
            InsuranceUi.Card(new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }), actions,
            UiText.T("اسم المريض: اختر عميلًا مسجلًا أو اكتب الاسم.\nرقم العضوية: الرقم على بطاقة التأمين، وهو مطلوب.\nرقم البوليصة: اختياري.\nنسبة خصم العميل: النسبة التي لا يدفعها المريض. إذا كان التأمين يغطي 80% اكتب 80.\nالخصم التعاقدي: يأتي من بيانات الشركة، وهو خصم عليك وليس على المريض.\nمثال: فاتورة 100، خصم العميل 80%، التعاقدي 10%: يدفع المريض 20، وعلى الشركة 70، وصافي الفاتورة 90.\n(تطبيق التأمين) لا يحفظ الفاتورة. بعده اضغط الدفع واستلم حصة المريض.",
                "Patient name: pick a registered customer or type the name.\nMember number: the number on the insurance card, required.\nPolicy number: optional.\nCustomer discount: the percentage the patient does not pay. If insurance covers 80%, enter 80.\nContractual discount: comes from the company, and is your cost, not the patient's.\nExample: invoice 100, customer discount 80%, contractual 10%: patient pays 20, insurer owes 70, invoice total 90.\nApply insurance does not save the invoice. Then press payment and collect the patient share."));
        var customerList = customers.ToList();
        InsuranceUi.Search(_customer,customerList,x=>x.Name ?? string.Empty);
        _customer.DisplayMemberPath = "Name";
        _customer.SelectedItem = customerList.FirstOrDefault(x=>x.Id == (current?.CustomerId ?? customerId));
        if (current != null) _customer.Text = current.CustomerName;
        _phone.Text = current?.Phone ?? string.Empty; _member.Text = current?.MemberNumber ?? string.Empty;
        _policy.Text = current?.PolicyNumber ?? string.Empty; _percent.Text = (current?.CustomerDiscountPercent ?? 0m).ToString("0.######");
        _percent.TextChanged += (_,_) => UpdateSummary();
        _company.SelectionChanged += (_,_) => Dispatcher.BeginInvoke(new Action(UpdateSummary));
        _company.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_,_)=>UpdateSummary()));
        Loaded += Load;
        Closing += (_,e)=> { if (_busy) e.Cancel=true; };
    }

    private InsuranceCompanyDto? SelectedCompany => _company.SelectedItem is InsuranceCompanyDto c
        && string.Equals(_company.Text,c.Name,StringComparison.OrdinalIgnoreCase) ? c : null;
    private async void Load(object sender, RoutedEventArgs e)
    {
        _busy=true;
        try
        {
            var result=await _service.GetCompaniesAsync(activeOnly:true);
            if (!result.Success) throw new InvalidOperationException(result.Message);
            var companies=result.Data ?? new List<InsuranceCompanyDto>();
            _company.DisplayMemberPath="Name";
            InsuranceUi.Search(_company,companies,x=>x.Name);
            _company.SelectedItem=companies.FirstOrDefault(x=>x.Id==_original?.InsuranceCompanyId);
            UpdateSummary();
        }
        catch(Exception ex) { MessageBox.Show(this,UiText.T("تعذر تحميل شركات التأمين.","Could not load insurance companies.")+"\n"+ex.Message,Title); }
        finally { _busy=false; }
    }
    private void UpdateSummary()
    {
        _apply.IsEnabled=false;
        var company=SelectedCompany; _contract.Text=company?.ContractualDiscountPercent.ToString("0.######") ?? "—";
        if(company==null || !decimal.TryParse(_percent.Text,out var percent))
        { _summary.Text=UiText.T("اختر شركة التأمين وأدخل نسبة خصم صحيحة.","Select an insurance company and enter a valid discount percentage."); return; }
        if (_total < 0m || percent < 0m || percent > 100m
            || company.ContractualDiscountPercent < 0m || company.ContractualDiscountPercent > percent)
        {
            _summary.Text=UiText.T("النسب من 0 إلى 100، والخصم التعاقدي لا يتجاوز خصم العميل.","Percentages must be 0–100; contractual discount cannot exceed customer discount.");
            return;
        }
        try
        {
            var c=PosInsuranceBillingService.Calculate(_total,percent,company.ContractualDiscountPercent);
            _summary.Text=$"{UiText.T("الإجمالي الأصلي","Original total")}: {c.OriginalTotal:0.000}   |   {UiText.T("خصم العميل","Customer discount")}: {c.CustomerDiscountAmount:0.000}\n"
                +$"{UiText.T("يدفع المريض","Patient pays")}: {c.PatientAmount:0.000}   |   {UiText.T("الخصم التعاقدي","Contractual discount")}: {c.ContractualDiscountAmount:0.000}\n"
                +$"{UiText.T("ذمة شركة التأمين","Insurance receivable")}: {c.InsurerAmount:0.000}   |   {UiText.T("صافي الفاتورة","Invoice total")}: {c.InvoiceTotal:0.000}";
            _apply.IsEnabled=true;
        }
        catch(ArgumentException) { _summary.Text=UiText.T("النسب من 0 إلى 100، والخصم التعاقدي لا يتجاوز خصم العميل.","Percentages must be 0–100; contractual discount cannot exceed customer discount."); }
    }
    private void Apply(object sender,RoutedEventArgs e)
    {
        if(SelectedCompany is not InsuranceCompanyDto company || !decimal.TryParse(_percent.Text,out var percent)
            || string.IsNullOrWhiteSpace(_customer.Text) || string.IsNullOrWhiteSpace(_member.Text))
        { MessageBox.Show(this,UiText.T("أكمل اسم المريض ورقم العضوية وشركة التأمين والنسبة.","Complete patient name, member number, insurance company and percentage."),Title); return; }
        if (_total < 0m || percent < 0m || percent > 100m
            || company.ContractualDiscountPercent < 0m || company.ContractualDiscountPercent > percent)
        { UpdateSummary(); return; }
        try { Details=PosInsuranceBillingService.Calculate(_total,percent,company.ContractualDiscountPercent); }
        catch(ArgumentException) { UpdateSummary(); return; }
        Details.InsuranceCompanyId=company.Id; Details.CustomerName=_customer.Text.Trim();
        Details.CustomerId=_customer.SelectedItem is UserReadDto u && string.Equals(u.Name,_customer.Text,StringComparison.OrdinalIgnoreCase) ? u.Id : null;
        Details.Phone=_phone.Text.Trim(); Details.MemberNumber=_member.Text.Trim(); Details.PolicyNumber=_policy.Text.Trim();
        DialogResult=true;
    }
}

internal static class InsuranceUi
{
    // Everything here comes from UI/Styles/DocumentForm.xaml, so code-built windows match the XAML ones.
    private static T Res<T>(string key) => (T)System.Windows.Application.Current.FindResource(key);
    internal static Brush Background => Res<Brush>("Doc.PageBackground");
    internal static Border Card(UIElement content, string style = "Doc.Card") => new() { Style = Res<Style>(style), Child = content };
    internal static TextBlock Label(string text) => new() { Text = text, Style = Res<Style>("Doc.FieldLabel") };
    internal static Button Button(string text, bool primary = false) => new()
    {
        Content = text, Margin = new Thickness(0, 0, 10, 0),
        Style = Res<Style>(primary ? "Doc.PrimaryButton" : "Doc.SecondaryButton")
    };
    internal static void StyleInput(FrameworkElement input)
    {
        var key = input switch
        {
            TextBox => "Doc.InputBox",
            ComboBox => "Doc.ComboBox",
            DatePicker => "Doc.FilterDatePicker",
            TextBlock => "Doc.ValueText",
            _ => null
        };
        if (key != null) input.Style = Res<Style>(key);
    }
    /// <summary>Shared window layout: 64px header, content, fixed bottom bar.</summary>
    internal static Grid Shell(string title, string subtitle, UIElement body, UIElement footer, string? help = null)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new() { Height = new GridLength(64) });
        root.RowDefinitions.Add(new());
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock { Text = title, Style = Res<Style>("Doc.ReportHeaderTitle") });
        if (help != null)
        {
            var mark = new Button();
            RaccoonWarehouse.Helpers.HelpIcon.SetText(mark, help);
            titleRow.Children.Add(mark);
        }
        titles.Children.Add(titleRow);
        titles.Children.Add(new TextBlock { Text = subtitle, Style = Res<Style>("Doc.ReportHeaderSubtitle") });
        var header = new Border { Style = Res<Style>("Doc.HeaderBar"), Child = titles };
        var content = new Border { Margin = new Thickness(24, 16, 24, 0), Child = body };
        var bar = new Border { Style = Res<Style>("Doc.ActionBar"), Child = footer };
        Grid.SetRow(content, 1); Grid.SetRow(bar, 2);
        root.Children.Add(header); root.Children.Add(content); root.Children.Add(bar);
        return root;
    }
    internal static void Search<T>(ComboBox combo,List<T> all,Func<T,string> name)
    {
        combo.ItemsSource=all; var filtering=false;
        combo.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>
        {
            if(filtering || !combo.IsKeyboardFocusWithin || combo.SelectedItem is T selected && name(selected)==combo.Text) return;
            var text=combo.Text;
            filtering=true;
            try
            {
                var editor=combo.Template.FindName("PART_EditableTextBox",combo) as TextBox;
                var caret=editor?.CaretIndex ?? text.Length;
                combo.SelectedItem=null;
                combo.ItemsSource=all.Where(x=>name(x).Contains(text,StringComparison.OrdinalIgnoreCase)).Take(30).ToList();
                combo.Text=text; combo.IsDropDownOpen=true;
                if(editor!=null) editor.CaretIndex=Math.Min(caret,text.Length);
            }
            finally { filtering=false; }
        }));
    }
}
