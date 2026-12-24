using RaccoonWarehouse.Application.Service.Checks;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse
{
    /// <summary>
    /// All explanatory texts of the checks screens in one place (Arabic / English).
    /// </summary>
    internal static class CheckHelpTexts
    {
        public static string StatusName(CheckStatus status) => status switch
        {
            CheckStatus.Pending => UiText.T("معلق", "Pending"),
            CheckStatus.Deposited => UiText.T("مودع", "Deposited"),
            CheckStatus.Cleared => UiText.T("مصفّى", "Cleared"),
            CheckStatus.Bounced => UiText.T("راجع", "Bounced"),
            CheckStatus.Cancelled => UiText.T("ملغى", "Cancelled"),
            _ => UiText.T("معلق", "Pending")
        };

        public static string Days(int count) => UiText.T(
            count switch
            {
                1 => "يوم",
                2 => "يومين",
                <= 10 => $"{count} أيام",
                _ => $"{count} يوم"
            },
            count == 1 ? "1 day" : $"{count} days");

        public static string DirectionName(bool isIssued) => isIssued
            ? UiText.T("شيك صادر (كتبناه لجهة أخرى)", "Issued check (written by us)")
            : UiText.T("شيك وارد (استلمناه من جهة أخرى)", "Received check");

        public static string ActionTitle(CheckStatus target) => target switch
        {
            CheckStatus.Deposited => UiText.T("إيداع الشيك", "Deposit check"),
            CheckStatus.Cleared => UiText.T("تصفية الشيك", "Clear check"),
            CheckStatus.Bounced => UiText.T("شيك راجع", "Bounced check"),
            CheckStatus.Cancelled => UiText.T("إلغاء الشيك", "Cancel check"),
            _ => UiText.T("تغيير حالة الشيك", "Change check status")
        };

        public static string ActionExplanation(CheckStatus target, bool isIssued, CheckStatus current)
        {
            switch (target)
            {
                case CheckStatus.Deposited:
                    return UiText.T(
                        "استخدمه عند تسليم الشيك للبنك. الشيك ينتقل من صندوق الشيكات إلى \"شيكات تحت التحصيل\"، ولا يدخل رصيد البنك إلا بعد التصفية.",
                        "Use it when you hand the check to the bank. The check moves from checks in hand to \"checks under collection\". It does not reach the bank balance until it is cleared.");

                case CheckStatus.Cleared:
                    return isIssued
                        ? UiText.T(
                            "استخدمه عندما يصرف المورد الشيك ويُخصم المبلغ من حسابك في البنك. بذلك ينتهي التزامك عن هذا الشيك.",
                            "Use it when the supplier cashes the check and the bank charges your account. This settles your obligation for the check.")
                        : UiText.T(
                            "استخدمه عندما يحصّل البنك الشيك وينزل المبلغ في رصيدك فعليًا. من هنا فقط يعتبر المبلغ مقبوضًا.",
                            "Use it when the bank collects the check and the amount reaches your balance. Only now is the money actually received.");

                case CheckStatus.Bounced:
                    if (isIssued)
                        return UiText.T(
                            "استخدمه عندما يرجع شيكك من البنك دون صرف. يعود المبلغ دينًا عليك للمورد وتحتاج أن تدفعه بطريقة أخرى.",
                            "Use it when your check is returned unpaid. The amount becomes payable to the supplier again and must be paid another way.");

                    return current == CheckStatus.Pending
                        ? UiText.T(
                            "استخدمه عندما يرفض البنك الشيك (رصيد غير كافٍ، توقيع غير مطابق، حساب مغلق). يعود المبلغ دينًا على صاحب الشيك كأنه لم يدفع.",
                            "Use it when the bank refuses the check (insufficient funds, signature mismatch, closed account). The amount becomes due from the payer again.")
                        : UiText.T(
                            "استخدمه عندما يعيد البنك الشيك بعد إيداعه دون تحصيل. يُلغى أثر الإيداع ويعود المبلغ دينًا على صاحب الشيك كأنه لم يدفع.",
                            "Use it when the bank returns the check after deposit without collecting it. The deposit is undone and the amount becomes due from the payer again.");

                case CheckStatus.Cancelled:
                    return isIssued
                        ? UiText.T(
                            "استخدمه عندما تسترجع الشيك من المورد قبل صرفه. يعود دينك للمورد كما كان قبل الشيك.",
                            "Use it when you take the check back from the supplier before it is cashed. Your payable to the supplier returns as it was.")
                        : UiText.T(
                            "استخدمه عندما تعيد الشيك لصاحبه قبل إيداعه (دفع بطريقة أخرى أو استبدله بشيك جديد). يعود المبلغ دينًا عليه حتى يدفع.",
                            "Use it when you give the check back before depositing it (paid another way or replaced). The amount becomes due from the payer until paid.");

                default:
                    return string.Empty;
            }
        }

        public static string NoJournalNote => UiText.T(
            "لا يوجد قيد لهذه الحركة: هذا الشيك أُودع قبل تحديث النظام وقيد إيداعه مرحّل على البنك مباشرة، فتتغير الحالة فقط.",
            "No entry for this step: this check was deposited before the system update and its deposit was posted straight to the bank, so only the status changes.");

        public static (string Title, string Text) Workflow => (
            UiText.T("دورة حياة الشيك", "Check life cycle"),
            UiText.T(
                "الشيك الوارد (من عميل): معلق ← مودع ← مصفّى.\n" +
                "الشيك الصادر (لمورد): معلق ← مصفّى.\n\n" +
                "في أي وقت قبل التصفية قد يصبح الشيك راجعًا أو ملغى.\n" +
                "كل تغيير حالة يرحّل قيدًا محاسبيًا تراه قبل التأكيد.\n\n" +
                "لتغيير الحالة: حدّد الشيك ثم اختر الحركة من الأزرار فوق الجدول، أو بالزر الأيمن.",
                "Received check (from a customer): Pending → Deposited → Cleared.\n" +
                "Issued check (to a supplier): Pending → Cleared.\n\n" +
                "Before clearing, a check may bounce or be cancelled.\n" +
                "Every status change posts a journal entry that you see before confirming.\n\n" +
                "To change the status: select the check and use the buttons above the table, or right-click it."));

        public static (string Title, string Text) Statuses => (
            UiText.T("معنى الحالات", "What the statuses mean"),
            UiText.T(
                "معلق: الشيك بيدك (وارد) أو عند المورد ولم يُصرف (صادر).\n" +
                "مودع: سلّمته للبنك ولم يُحصّل بعد؛ المبلغ تحت التحصيل وليس في الرصيد.\n" +
                "مصفّى: البنك حصّله (وارد) أو خصمه من حسابك (صادر).\n" +
                "راجع: البنك رفض صرفه؛ يعود المبلغ دينًا على صاحبه.\n" +
                "ملغى: أُعيد الشيك لصاحبه باتفاق الطرفين قبل وصوله للبنك.",
                "Pending: the check is in your hand (received) or with the supplier, not cashed (issued).\n" +
                "Deposited: handed to the bank but not collected yet; the amount is under collection.\n" +
                "Cleared: the bank collected it (received) or charged your account (issued).\n" +
                "Bounced: the bank refused it; the amount becomes due again.\n" +
                "Cancelled: the check was returned by agreement before reaching the bank."));

        public static (string Title, string Text) Search => (
            UiText.T("البحث", "Search"),
            UiText.T(
                "ابحث برقم الشيك، اسم البنك، رقم الفاتورة أو السند، اسم الجهة، المبلغ أو الملاحظات.",
                "Search by check number, bank, invoice or voucher number, party name, amount or notes."));

        public static (string Title, string Text) Source => (
            UiText.T("مصدر الشيك", "Check source"),
            UiText.T(
                "المستند الذي سُجّل الشيك عليه: فاتورة (بيع أو شراء) أو سند (قبض أو صرف). قيد استلام أو إصدار الشيك موجود في هذا المستند. أول المدة: شيك كان موجودًا قبل بدء العمل على النظام، وقيده قيد أول المدة.",
                "The document the check was recorded on: an invoice (sale or purchase) or a voucher (receipt or payment). The entry that received or issued the check lives in that document. Opening: a check that existed before the system was started; its entry is the opening entry."));

        public static (string Title, string Text) PartyType => (
            UiText.T("نوع الجهة", "Party type"),
            UiText.T(
                "العملاء: شيكات استلمتها. الموردون: شيكات أصدرتها في الغالب. غير مرتبط: شيك بلا عميل أو مورد.",
                "Customers: checks you received. Suppliers: mostly checks you issued. Unlinked: a check with no customer or supplier."));

        public static (string Title, string Text) Party => (
            UiText.T("الجهة", "Party"),
            UiText.T(
                "اختر عميلًا أو موردًا محددًا، أو اكتب جزءًا من الاسم لتصفية الشيكات.",
                "Pick a specific customer or supplier, or type part of the name to filter the checks."));

        public static (string Title, string Text) DueDates => (
            UiText.T("تاريخ الاستحقاق", "Due date"),
            UiText.T(
                "التاريخ المكتوب على الشيك، ولا يُصرف قبله. حدّد \"من\" و\"إلى\" لعرض الشيكات المستحقة في فترة معينة، مثل شيكات هذا الأسبوع.",
                "The date written on the check; it cannot be cashed earlier. Set From and To to list checks due in a period, for example this week."));

        public static (string Title, string Text) MovementDate => (
            UiText.T("تاريخ الحركة", "Movement date"),
            UiText.T(
                "التاريخ الفعلي للحركة كما في إشعار أو كشف البنك، وهو تاريخ القيد المحاسبي. لا يُقبل تاريخ مستقبلي.",
                "The actual date of the step as shown on the bank advice or statement. It becomes the journal entry date. A future date is not accepted."));

        public static (string Title, string Text) AmountLocked => (
            UiText.T("لماذا المبلغ مقفل؟", "Why is the amount locked?"),
            UiText.T(
                "مبلغ الشيك مرحّل في قيد الفاتورة أو السند. لتغييره عدّل المستند المصدر حتى يبقى سجل الشيكات مطابقًا للحسابات. شيك أول المدة: ألغِه ثم أدخله من جديد بالمبلغ الصحيح.",
                "The check amount is posted in the invoice or voucher entry. Change it on the source document so the check register stays in line with the books. Opening check: cancel it, then enter it again with the right amount."));

        public static string RuleMessage(CheckRuleError error) => error switch
        {
            CheckRuleError.AlreadyInStatus => UiText.T("الشيك موجود بالفعل في هذه الحالة.", "This check is already in the requested status."),
            CheckRuleError.IssuedCannotBeDeposited => UiText.T("الشيك الصادر للمورد لا يتم إيداعه؛ استخدم تصفية عند خصمه من البنك.", "An issued supplier check is not deposited; use Cleared when it is charged by the bank."),
            CheckRuleError.OnlyPendingCanBeDeposited => UiText.T("يمكن إيداع الشيك المعلق فقط.", "Only pending checks can be deposited."),
            CheckRuleError.DepositBeforeClearing => UiText.T("يجب إيداع الشيك قبل تصفيته.", "Deposit the check before clearing it."),
            CheckRuleError.OnlyPendingIssuedCanBeCleared => UiText.T("يمكن تصفية الشيك الصادر المعلق فقط.", "Only a pending issued check can be cleared."),
            CheckRuleError.OnlyPendingCanBeCancelled => UiText.T("يمكن إلغاء الشيك المعلق فقط.", "Only pending checks can be cancelled."),
            CheckRuleError.OnlyPendingIssuedCanBeBounced => UiText.T("يمكن إرجاع الشيك الصادر المعلق فقط.", "Only a pending issued check can be bounced."),
            CheckRuleError.CannotBounceFromCurrentStatus => UiText.T("لا يمكن تغيير حالة الشيك إلى راجع من الحالة الحالية.", "This check cannot be bounced from the current status."),
            CheckRuleError.AmountLocked => UiText.T("لا يمكن تغيير مبلغ الشيك؛ عدّل الفاتورة أو السند المصدر.", "The check amount cannot be changed; edit the source invoice or voucher."),
            CheckRuleError.FutureMovementDate => UiText.T("تاريخ الحركة لا يمكن أن يكون في المستقبل.", "The movement date cannot be in the future."),
            _ => UiText.T("لا يمكن تنفيذ هذه الحركة على الشيك.", "This action cannot be applied to the check.")
        };

        /// <summary>Turns a service failure message into a text for the user.</summary>
        public static string FromServiceMessage(string? message, string fallback)
        {
            if (CheckWorkflow.TryParseRuleMessage(message, out var error))
                return RuleMessage(error);

            return string.IsNullOrWhiteSpace(message) ? fallback : message;
        }
    }
}
