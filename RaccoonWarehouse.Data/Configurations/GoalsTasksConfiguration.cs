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
        var task = model.Entity<WorkTask>();
        task.ToTable("WorkTasks");
        task.Property(x => x.Title).HasMaxLength(200).IsRequired();
        task.Property(x => x.Description).HasMaxLength(4000);
        task.Property(x => x.Version).IsConcurrencyToken();
        task.HasOne(x => x.Goal).WithMany().HasForeignKey(x => x.GoalId).OnDelete(DeleteBehavior.Restrict);
        task.HasOne(x => x.ParentTask).WithMany().HasForeignKey(x => x.ParentTaskId).OnDelete(DeleteBehavior.Restrict);
        task.HasOne(x => x.AssignedEmployee).WithMany().HasForeignKey(x => x.AssignedEmployeeId).OnDelete(DeleteBehavior.Restrict);
        task.HasOne(x => x.ReviewerEmployee).WithMany().HasForeignKey(x => x.ReviewerEmployeeId).OnDelete(DeleteBehavior.Restrict);
        task.HasIndex(x => new { x.AssignedEmployeeId, x.Status, x.DueDate });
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
    }
}
