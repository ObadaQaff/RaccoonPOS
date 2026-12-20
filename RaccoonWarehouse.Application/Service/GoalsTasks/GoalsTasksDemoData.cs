using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Employees;
using RaccoonWarehouse.Domain.GoalsTasks;

namespace RaccoonWarehouse.Application.Service.GoalsTasks;

internal static class GoalsTasksDemoData
{
    internal static void Add(ApplicationDbContext db, int branchId, Employee? current, int author, bool english)
    {
        var today = DateTime.Today;
        var now = DateTime.UtcNow;
        string T(string ar, string en) => english ? en : ar;

        Employee Staff(string name, string role, int number)
        {
            var employee = new Employee
            {
                FullName = name, JobTitle = role, PrimaryBranchId = branchId,
                PhoneNumber = $"DEMO-{branchId}-{number}", ContractStartDate = today, EmploymentDate = today,
                CreatedDate = now, UpdatedDate = now
            };
            employee.BranchAssignments.Add(new EmployeeBranchAssignment
            {
                BranchId = branchId, StartDate = today, CreatedDate = now, UpdatedDate = now
            });
            db.Employees.Add(employee);
            return employee;
        }

        var manager = Staff(T("ريم سالم", "Reem Salem"), T("مديرة الفرع", "Branch manager"), 1);
        var pharmacist = Staff(T("د. سارة علي", "Dr Sara Ali"), T("صيدلانية", "Pharmacist"), 2);
        var cashier = Staff(T("عمر حسن", "Omar Hasan"), T("صيدلي", "Pharmacist"), 3);
        var warehouse = Staff(T("ليلى يوسف", "Leila Yousef"), T("أمينة المستودع", "Storekeeper"), 4);
        var buyer = Staff(T("رامي خالد", "Rami Khaled"), T("مسؤول مشتريات", "Purchasing officer"), 5);
        var assistant = Staff(T("نور أحمد", "Noor Ahmad"), T("خدمة العملاء", "Customer service"), 6);

        void Scenario(string title, string criteria, Employee owner, Employee lead, Employee support,
            string completed, string parentTitle, string childTitle, string review, string followUp, string comment)
        {
            var goal = new WorkGoal
            {
                Title = title, SuccessCriteria = criteria, OwnerEmployee = owner,
                DueDate = today.AddDays(14), Priority = WorkPriority.High,
                CreatedDate = now, UpdatedDate = now
            };
            WorkTask TaskRow(string text, Employee assignee, WorkStatus status, int days, WorkTask? parent = null)
            {
                var task = new WorkTask
                {
                    Title = text, AssignedEmployee = assignee, Goal = goal, ParentTask = parent,
                    ReviewerEmployee = assignee == manager ? pharmacist : manager,
                    DueDate = today.AddDays(days), Status = status,
                    Priority = days < 0 && status != WorkStatus.Done ? WorkPriority.Urgent : WorkPriority.Normal,
                    CreatedDate = now, UpdatedDate = now
                };
                db.Add(task);
                db.Add(new WorkTaskEntry { Task = task, AuthorUserId = author, Kind = WorkEntryKind.Activity,
                    Text = "TaskCreated", CreatedDate = now, UpdatedDate = now });
                if (assignee.UserId.HasValue)
                    db.Add(new WorkTaskNotification { Task = task, RecipientUserId = assignee.UserId.Value,
                        Message = "TaskAssigned", CreatedDate = now, UpdatedDate = now });
                return task;
            }
            TaskRow(completed, lead, WorkStatus.Done, -3);
            var parent = TaskRow(parentTitle, lead, WorkStatus.InProgress, 2);
            TaskRow(childTitle, support, WorkStatus.InProgress, -1, parent);
            var pending = TaskRow(review, support, WorkStatus.PendingReview, 3);
            TaskRow(followUp, current ?? owner, WorkStatus.ToDo, 7);
            db.Add(new WorkTaskEntry { Task = pending, AuthorUserId = author, Kind = WorkEntryKind.Comment,
                Text = comment, CreatedDate = now, UpdatedDate = now });
        }

        Scenario(T("تقليل خسائر انتهاء الصلاحية", "Reduce expiry losses"), T("مراجعة كل دفعات التسعين يوماً القادمة", "Review every lot expiring within 90 days"),
            pharmacist, warehouse, pharmacist, T("حصر دفعات الربع القادم", "List next quarter’s expiring lots"),
            T("ترتيب الرفوف حسب الصلاحية", "Sort shelves by expiry"), T("تدقيق رف أدوية الأطفال", "Check the paediatric shelf"),
            T("مراجعة قائمة الإرجاع للمورد", "Review supplier returns"), T("متابعة الدفعات بعد أسبوع", "Follow up on flagged lots"),
            T("ثلاث دفعات بانتظار اعتماد الإرجاع.", "Three lots await return approval."));
        Scenario(T("تسريع الدفع وقت الذروة", "Shorten peak checkout queues"), T("تقليل متوسط الانتظار إلى ثلاث دقائق", "Reduce average wait to three minutes"),
            manager, cashier, assistant, T("قياس انتظار الوردية المسائية", "Measure evening queue time"),
            T("تجربة مسار دفع سريع", "Pilot express checkout"), T("تسجيل أوقات عشر عمليات دفع", "Time ten checkouts"),
            T("مراجعة تغطية المناوبة", "Review peak staffing"), T("مقارنة الانتظار بعد التجربة", "Compare wait times after the pilot"),
            T("أطول انتظار كان بين السادسة والسابعة.", "The longest queues were between six and seven."));
        Scenario(T("تحسين دقة الجرد", "Improve stock count accuracy"), T("تفسير جميع فروقات الرف التجريبي", "Explain all discrepancies on the pilot shelf"),
            warehouse, warehouse, pharmacist, T("استخراج قائمة أرصدة الرف", "List shelf balances"),
            T("مطابقة الجرد اليدوي مع النظام", "Reconcile the physical count"), T("إعادة عد الأصناف المختلفة", "Recount mismatched items"),
            T("مراجعة محضر الفروقات", "Review discrepancy notes"), T("توثيق سبب كل فرق", "Document each discrepancy"),
            T("صنفان بحاجة للتحقق من وحدة التعبئة.", "Two pack sizes need verification."));
        Scenario(T("تحسين توفر الأصناف المطلوبة", "Improve availability of requested items"), T("متابعة عشرة أصناف كثيرة الطلب", "Track ten frequently requested items"),
            buyer, pharmacist, buyer, T("تجميع طلبات الزبائن غير المتوفرة", "List unfilled customer requests"),
            T("متابعة النواقص مع المورد", "Follow up shortages with the supplier"), T("تأكيد موعد تسليم البدائل", "Confirm substitute delivery dates"),
            T("مراجعة طلب التوريد", "Review the replenishment request"), T("مطابقة الأصناف عند الاستلام", "Verify delivered items"),
            T("المورد أكد موعد الشحنة الأولى.", "The supplier confirmed the first shipment."));
        Scenario(T("تجهيز حملة توعية صيدلانية", "Prepare a pharmacy awareness campaign"), T("تجهيز ركن التوعية قبل يوم الحملة", "Prepare the information stand before launch"),
            manager, pharmacist, assistant, T("تحديد موضوع التوعية", "Choose the campaign topic"),
            T("تجهيز مواد ركن التوعية", "Prepare materials for the stand"), T("تنسيق بطاقات الأسئلة الشائعة", "Lay out the FAQ cards"),
            T("اعتماد نص النشرة", "Approve the leaflet copy"), T("جمع ملاحظات الزوار", "Collect visitor feedback"),
            T("نسخة النشرة جاهزة للمراجعة النهائية.", "The leaflet is ready for final review."));
    }
}
