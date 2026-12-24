using System.Globalization;
using RaccoonWarehouse.Domain.GoalsTasks;

namespace RaccoonWarehouse.Application.Service.GoalsTasks;

/// <summary>Which notifications a goal deserves today. The dashboard has the same rules and keys (PosGoalAlerts): change both.</summary>
public static class GoalAlertRules
{
    public const int BehindEveryDays = 7;
    // The same limit as the "Off track" mark on the goal card.
    private const decimal BehindGap = 25;

    public static IEnumerable<(string Message, string Key)> For(WorkGoal goal, decimal percent, DateTime today)
    {
        // A new target is a new goal to reach, so its 50% and 100% count again.
        var target = goal.Measurement == GoalMeasurement.TaskCompletion ? "tasks" : (goal.TargetValue ?? 0).ToString("0.######", CultureInfo.InvariantCulture);
        if (percent >= 100)
        {
            yield return ("GoalAchieved", $"goal:{goal.Id}:100:{target}");
            yield break;
        }
        if (goal.DueDate?.Date < today)
        {
            yield return ("GoalEnded", $"goal:{goal.Id}:ended:{Day(goal.DueDate.Value)}");
            yield break;
        }
        if (percent >= 50) yield return ("GoalHalf", $"goal:{goal.Id}:50:{target}");
        if (goal.DueDate is not DateTime due) yield break;
        var start = (goal.StartDate ?? goal.CreatedDate.ToLocalTime()).Date;
        var total = (due.Date - start).TotalDays;
        var expected = total <= 0 ? 100m : (decimal)Math.Clamp((today - start).TotalDays / total, 0, 1) * 100m;
        if (expected - percent > BehindGap) yield return ("GoalBehind", $"goal:{goal.Id}:behind:{Day(today)}");
    }

    // Never in the calendar of the terminal's language: every program must write the same key.
    private static string Day(DateTime value) => value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
}
