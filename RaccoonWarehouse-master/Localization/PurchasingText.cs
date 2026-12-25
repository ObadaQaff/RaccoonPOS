using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Data;

namespace RaccoonWarehouse.Localization;

/// <summary>
/// Display texts for the purchasing screens (PR / PO / GRN): enum labels and the
/// English result messages returned by the purchasing services, shown in the UI language.
/// </summary>
public static class PurchasingText
{
    public static string Label(object? value) => value switch
    {
        PurchaseOrderStatus.Draft or PurchaseRequestStatus.Draft => UiText.T("مسودة", "Draft"),
        PurchaseOrderStatus.Submitted or PurchaseRequestStatus.Submitted => UiText.T("مقدم", "Submitted"),
        PurchaseOrderStatus.Approved or PurchaseRequestStatus.Approved => UiText.T("معتمد", "Approved"),
        PurchaseOrderStatus.Rejected or PurchaseRequestStatus.Rejected => UiText.T("مرفوض", "Rejected"),
        PurchaseOrderStatus.Cancelled or PurchaseRequestStatus.Cancelled => UiText.T("ملغي", "Cancelled"),
        PurchaseOrderStatus.Converted => UiText.T("محول", "Converted"),
        // The catalog category is called "drugs" only in medical activities (pharmacy, drug warehouse).
        PurchaseRequestCategory.Drugs => RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersMedicalParties
            ? UiText.T("أدوية", "Drugs")
            : UiText.T("أصناف", "Products"),
        PurchaseRequestCategory.Other => UiText.T("أخرى", "Other"),
        PurchaseRequestLineDecision.Pending => UiText.T("قيد المراجعة", "Pending"),
        PurchaseRequestLineDecision.Approved => UiText.T("معتمد", "Approved"),
        PurchaseRequestLineDecision.Rejected => UiText.T("مرفوض", "Rejected"),
        string s when s.Equals("HIGH", StringComparison.OrdinalIgnoreCase) => UiText.T("عالية", "High"),
        string s when s.Equals("MEDIUM", StringComparison.OrdinalIgnoreCase) => UiText.T("متوسطة", "Medium"),
        string s when s.Equals("LOW", StringComparison.OrdinalIgnoreCase) => UiText.T("منخفضة", "Low"),
        string s when string.IsNullOrWhiteSpace(s) => "-",
        null => "-",
        _ => value.ToString() ?? "-"
    };

    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        // Purchase orders
        ["A cancellation reason is required."] = "سبب الإلغاء مطلوب.",
        ["A payment note is required."] = "ملاحظة الدفع مطلوبة.",
        ["A purchase order must contain at least one line."] = "يجب أن يحتوي أمر الشراء على صنف واحد على الأقل.",
        ["A rejection reason is required."] = "سبب الرفض مطلوب.",
        ["Approved free-text lines cannot create a purchase order. Link each approved item to a catalog product first."] = "لا يمكن إنشاء أمر شراء من أسطر نصية حرة. اربط كل صنف معتمد بصنف من الكتالوج أولاً.",
        ["Every purchase order line must have a product, unit, and positive quantity."] = "كل سطر في أمر الشراء يجب أن يحتوي على صنف ووحدة وكمية أكبر من صفر.",
        ["One or more approved lines already belong to a purchase order. Duplicate purchase orders were not created."] = "بعض الأسطر المعتمدة مرتبطة بأمر شراء مسبقاً. لم يتم إنشاء أوامر مكررة.",
        ["One or more purchase request lines were not found."] = "لم يتم العثور على بعض أسطر طلب الشراء.",
        ["Only approved purchase request lines can generate a purchase order."] = "يمكن إنشاء أمر شراء من أسطر طلب معتمد فقط.",
        ["Only approved purchase requests can generate purchase orders."] = "يمكن إنشاء أوامر شراء من الطلبات المعتمدة فقط.",
        ["Only submitted or approved purchase orders can be cancelled."] = "يمكن إلغاء أوامر الشراء المقدمة أو المعتمدة فقط.",
        ["Only submitted purchase orders can be approved."] = "يمكن اعتماد أوامر الشراء المقدمة فقط.",
        ["Only submitted purchase orders can be rejected."] = "يمكن رفض أوامر الشراء المقدمة فقط.",
        ["Purchase order cancelled."] = "تم إلغاء أمر الشراء.",
        ["Purchase order lines must match their purchase request products."] = "أسطر أمر الشراء يجب أن تطابق أصناف طلب الشراء.",
        ["Purchase order rejected."] = "تم رفض أمر الشراء.",
        ["Purchase order submitted for approval."] = "تم حفظ أمر الشراء وإرساله للاعتماد.",
        ["Purchase order was not found."] = "لم يتم العثور على أمر الشراء.",
        ["Purchase order approved. No inventory or accounting entry was posted."] = "تم اعتماد أمر الشراء. لم يتم تسجيل أي حركة مخزون أو قيد محاسبي.",
        ["Purchase order payment status updated to paid."] = "تم تحديث حالة الدفع إلى مدفوع.",
        ["Rejected or cancelled purchase orders cannot be marked as paid."] = "لا يمكن تسجيل أمر مرفوض أو ملغي كمدفوع.",
        ["The approved purchase request has no approved lines."] = "طلب الشراء المعتمد لا يحتوي على أسطر معتمدة.",
        ["This purchase order has goods receipts and cannot be cancelled."] = "لا يمكن إلغاء أمر الشراء لأنه يحتوي على استلامات بضاعة.",
        ["Only submitted or rejected purchase orders can be edited."] = "يمكن تعديل أوامر الشراء المقدمة أو المرفوضة فقط.",
        ["One or more purchase order lines were not found."] = "لم يتم العثور على بعض أسطر أمر الشراء.",
        ["Purchase order updated and submitted for approval."] = "تم تعديل أمر الشراء وإرساله للاعتماد.",
        ["This purchase order is already marked as paid."] = "أمر الشراء مسجل كمدفوع مسبقاً.",
        // Purchase requests
        ["A purchase request must contain at least one line."] = "يجب أن يحتوي طلب الشراء على صنف واحد على الأقل.",
        ["A valid purchase request is required."] = "يلزم طلب شراء صحيح.",
        ["At least one request line is required."] = "يلزم سطر واحد على الأقل في الطلب.",
        ["Drug requests must use products and purchase units from the catalog."] = "طلبات الأدوية يجب أن تستخدم أصنافاً ووحدات شراء من الكتالوج.",
        ["Duplicate product lines are not allowed."] = "لا يُسمح بتكرار الصنف في أكثر من سطر.",
        ["Enter an overall review note when rejecting the purchase request."] = "اكتب ملاحظة مراجعة عامة عند رفض طلب الشراء.",
        ["Every purchase request line must have an item name and positive quantity."] = "كل سطر في الطلب يجب أن يحتوي على اسم صنف وكمية أكبر من صفر.",
        ["Only draft or rejected purchase requests can be edited."] = "يمكن تعديل الطلبات المسودة أو المرفوضة فقط.",
        ["Only draft or submitted purchase requests can be rejected."] = "يمكن رفض الطلبات المسودة أو المقدمة فقط.",
        ["Only draft purchase requests can be deleted."] = "يمكن حذف الطلبات المسودة فقط.",
        ["Only draft purchase requests can be submitted."] = "يمكن إرسال الطلبات المسودة فقط.",
        ["Only submitted purchase requests can be approved."] = "يمكن اعتماد الطلبات المقدمة فقط.",
        ["Only submitted purchase requests can be reviewed."] = "يمكن مراجعة الطلبات المقدمة فقط.",
        ["Other requests must contain free-text lines only."] = "طلبات «أخرى» يجب أن تحتوي على أسطر نصية حرة فقط.",
        ["Purchase request deleted."] = "تم حذف طلب الشراء.",
        ["Purchase request rejected."] = "تم رفض طلب الشراء.",
        ["Purchase request saved as draft."] = "تم حفظ طلب الشراء كمسودة.",
        ["Purchase request submitted for approval."] = "تم إرسال طلب الشراء للاعتماد.",
        ["Purchase request updated as draft."] = "تم تحديث طلب الشراء كمسودة.",
        ["Purchase request was not found."] = "لم يتم العثور على طلب الشراء.",
        ["Purchase request approved. No inventory or accounting entry was posted."] = "تم اعتماد طلب الشراء. لم يتم تسجيل أي حركة مخزون أو قيد محاسبي.",
        ["The approval data contains duplicate request lines."] = "بيانات الاعتماد تحتوي على أسطر مكررة.",
        ["The approval data does not match the submitted request lines."] = "بيانات الاعتماد لا تطابق أسطر الطلب المقدم.",
        // Goods receipts
        ["A goods receipt must contain at least one line."] = "يجب أن يحتوي الاستلام على صنف واحد على الأقل.",
        ["A purchase-order line can appear only once in a receipt."] = "سطر أمر الشراء يظهر مرة واحدة فقط في الاستلام.",
        ["Enter a reason for every rejected or damaged quantity."] = "اكتب سبباً لكل كمية مرفوضة أو تالفة.",
        ["Every receipt line must belong to the selected purchase order."] = "كل أسطر الاستلام يجب أن تتبع أمر الشراء المحدد.",
        ["Every receipt line must have a positive received quantity and no negative quantities."] = "كل سطر استلام يجب أن يحتوي على كمية مستلمة أكبر من صفر وبدون كميات سالبة.",
        ["Expiry date is required for accepted purchase stock."] = "تاريخ الانتهاء مطلوب للكميات المقبولة.",
        ["Expiry date is required for accepted quantities."] = "تاريخ الانتهاء مطلوب للكميات المقبولة.",
        ["Goods receipt confirmed. No stock movement was posted."] = "تم تأكيد الاستلام. لم يتم تسجيل أي حركة مخزون.",
        ["Goods receipt was already confirmed."] = "تم تأكيد الاستلام مسبقاً.",
        ["Goods receipt was not found."] = "لم يتم العثور على الاستلام.",
        ["Goods receipts can only be created for an approved purchase order."] = "يمكن إنشاء استلام لأمر شراء معتمد فقط.",
        ["Only receipts waiting for quality confirmation can be confirmed."] = "يمكن تأكيد الاستلامات التي تنتظر فحص الجودة فقط.",
        ["Rejected and damaged quantities cannot exceed the received quantity."] = "الكميات المرفوضة والتالفة لا يمكن أن تتجاوز الكمية المستلمة.",
    };

    // Messages that carry a name or number.
    private static readonly (Regex Pattern, string Arabic)[] Patterns =
    {
        (new Regex(@"^Created (\d+) purchase order\(s\) from approved PR (.+)\.$"), "تم إنشاء $1 أمر شراء من طلب الشراء المعتمد $2."),
        (new Regex(@"^The approved purchase unit is not valid for (.+)\.$"), "وحدة الشراء المعتمدة غير صالحة للصنف $1."),
        (new Regex(@"^Approved price for (.+) cannot be negative\.$"), "السعر المعتمد للصنف $1 لا يمكن أن يكون سالباً."),
        (new Regex(@"^Approved quantity for (.+) must be greater than zero and no more than the requested quantity\.$"), "الكمية المعتمدة للصنف $1 يجب أن تكون أكبر من صفر ولا تتجاوز الكمية المطلوبة."),
        (new Regex(@"^Choose approve or reject for (.+)\.$"), "اختر اعتماد أو رفض للصنف $1."),
        (new Regex(@"^Enter a rejection note for (.+)\.$"), "اكتب سبب رفض الصنف $1."),
        (new Regex(@"^Product (.+) was not found\.$"), "لم يتم العثور على الصنف $1."),
        (new Regex(@"^The selected purchase unit is not valid for (.+)\.$"), "وحدة الشراء المحددة غير صالحة للصنف $1."),
        (new Regex(@"^Accepted quantity exceeds the remaining quantity for purchase-order line (.+)\.$"), "الكمية المقبولة تتجاوز الكمية المتبقية لسطر أمر الشراء $1."),
        (new Regex(@"^Receipt quantity exceeds the remaining quantity for purchase-order line (.+)\.$"), "كمية الاستلام تتجاوز الكمية المتبقية لسطر أمر الشراء $1."),
        (new Regex(@"^Goods receipt (.+) saved\. No stock movement was posted\.$"), "تم حفظ الاستلام $1. لم يتم تسجيل أي حركة مخزون."),
    };

    /// <summary>Service result message in the UI language; unknown messages are returned unchanged.</summary>
    public static string Message(string? message)
    {
        if (string.IsNullOrWhiteSpace(message) || UiText.IsEnglish)
            return message ?? string.Empty;

        var lines = message.Split('\n');
        for (var i = 0; i < lines.Length; i++)
            lines[i] = TranslateLine(lines[i].TrimEnd('\r'));
        return string.Join("\n", lines);
    }

    private static string TranslateLine(string line)
    {
        var trimmed = line.Trim();
        if (Messages.TryGetValue(trimmed, out var arabic))
            return arabic;
        foreach (var (pattern, replacement) in Patterns)
        {
            if (pattern.IsMatch(trimmed))
                return pattern.Replace(trimmed, replacement);
        }
        return line;
    }
}

/// <summary>XAML converter: purchasing enum / priority value → display label.</summary>
public sealed class PurchasingLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => PurchasingText.Label(value);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
