using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Domain.GoalsTasks;

namespace RaccoonWarehouse.Data.Configurations;

public static class GoalsTasksConfiguration
{
    public static void Configure(ModelBuilder model)
    {
        var goal = model.Entity<WorkGoal>();
        goal.ToTable("WorkGoals");
        goal.Property(x => x.Title).HasMaxLength(200).IsRequired();
        goal.Property(x => x.Description).HasMaxLength(4000);
        goal.Property(x => x.SuccessCriteria).HasMaxLength(2000);
        goal.Property(x => x.Version).IsConcurrencyToken();
        goal.HasOne(x => x.OwnerEmployee).WithMany().HasForeignKey(x => x.OwnerEmployeeId).OnDelete(DeleteBehavior.Restrict);
        goal.HasIndex(x => new { x.OwnerEmployeeId, x.IsArchived });
        var goalOwner = model.Entity<WorkGoalOwner>();
        goalOwner.ToTable("WorkGoalOwners");
        goalOwner.HasKey(x => new { x.GoalId, x.EmployeeId });
        goalOwner.HasOne(x => x.Goal).WithMany(x => x.Owners).HasForeignKey(x => x.GoalId).OnDelete(DeleteBehavior.Cascade);
        goalOwner.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        var task = model.Entity<WorkTask>();
        task.ToTable("WorkTasks");
        task.Property(x => x.Title).HasMaxLength(200).IsRequired();
        task.Property(x => x.Description).HasMaxLength(4000);
        task.Property(x => x.Version).IsConcurrencyToken();
        task.HasOne(x => x.Goal).WithMany().HasForeignKey(x => x.GoalId).OnDelete(DeleteBehavior.Restrict);
        task.HasIndex(x => x.GoalId).IsUnique().HasFilter("[IsGoalCounter] = 1 AND [GoalId] IS NOT NULL").HasDatabaseName("IX_WorkTasks_GoalCounter");
        task.HasOne(x => x.ParentTask).WithMany().HasForeignKey(x => x.ParentTaskId).OnDelete(DeleteBehavior.Restrict);
        task.HasOne(x => x.AssignedEmployee).WithMany().HasForeignKey(x => x.AssignedEmployeeId).OnDelete(DeleteBehavior.Restrict);
        task.HasOne(x => x.ReviewerEmployee).WithMany().HasForeignKey(x => x.ReviewerEmployeeId).OnDelete(DeleteBehavior.Restrict);
        task.HasIndex(x => new { x.AssignedEmployeeId, x.Status, x.DueDate });
        task.Property(x => x.OccurrenceDate).HasColumnType("date");
        task.HasOne<WorkTaskTemplate>().WithMany().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Restrict);
        task.HasIndex(x => new { x.TemplateId, x.OccurrenceDate, x.AssignedEmployeeId }).IsUnique()
            .HasFilter("[TemplateId] IS NOT NULL").HasDatabaseName("UX_WorkTasks_Template_Occurrence");
        var assignee = model.Entity<WorkTaskAssignee>();
        assignee.ToTable("WorkTaskAssignees");
        assignee.HasKey(x => new { x.TaskId, x.EmployeeId });
        assignee.HasOne(x => x.Task).WithMany(x => x.Assignees).HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Cascade);
        assignee.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        var entry = model.Entity<WorkTaskEntry>();
        entry.ToTable("WorkTaskEntries");
        entry.Property(x => x.Text).HasMaxLength(4000).IsRequired();
        entry.Property(x => x.FileName).HasMaxLength(255);
        entry.Property(x => x.FileContent).HasMaxLength(5 * 1024 * 1024);
        entry.HasOne(x => x.Task).WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        entry.HasIndex(x => new { x.TaskId, x.CreatedDate });
        var notice = model.Entity<WorkTaskNotification>();
        notice.ToTable("WorkTaskNotifications");
        notice.Property(x => x.Message).HasMaxLength(250).IsRequired();
        notice.HasOne(x => x.Task).WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Restrict);
        notice.HasIndex(x => new { x.RecipientUserId, x.IsRead });

        // Phase 4: checklists and recurring tasks (GOALS_TASKS_PHASE4_DATABASE_UPDATE.sql).
        var item = model.Entity<WorkTaskChecklistItem>();
        item.ToTable("WorkTaskChecklistItems");
        item.Property(x => x.Text).HasMaxLength(300).IsRequired();
        item.HasOne(x => x.Task).WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Cascade);
        item.HasIndex(x => new { x.TaskId, x.SortOrder });
        var template = model.Entity<WorkTaskTemplate>();
        template.ToTable("WorkTaskTemplates");
        template.Property(x => x.Title).HasMaxLength(200).IsRequired();
        template.Property(x => x.Description).HasMaxLength(4000);
        template.HasOne(x => x.Goal).WithMany().HasForeignKey(x => x.GoalId).OnDelete(DeleteBehavior.Restrict);
        template.HasOne(x => x.ReviewerEmployee).WithMany().HasForeignKey(x => x.ReviewerEmployeeId).OnDelete(DeleteBehavior.Restrict);
        var templateAssignee = model.Entity<WorkTaskTemplateAssignee>();
        templateAssignee.ToTable("WorkTaskTemplateAssignees");
        templateAssignee.HasKey(x => new { x.TemplateId, x.EmployeeId });
        templateAssignee.HasOne(x => x.Template).WithMany(x => x.Assignees).HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Cascade);
        templateAssignee.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        var templateItem = model.Entity<WorkTaskTemplateItem>();
        templateItem.ToTable("WorkTaskTemplateItems");
        templateItem.Property(x => x.Text).HasMaxLength(300).IsRequired();
        templateItem.HasOne(x => x.Template).WithMany(x => x.Items).HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Cascade);
        templateItem.HasIndex(x => new { x.TemplateId, x.SortOrder });
    }
}
