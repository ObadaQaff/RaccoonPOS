using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace RaccoonWarehouse.Data.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261217130000_AddGoalTaskCounter")]
public sealed class AddGoalTaskCounter : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(name: "IsGoalCounter", table: "WorkTasks", type: "bit", nullable: false, defaultValue: false);
        migrationBuilder.CreateIndex(name: "IX_WorkTasks_GoalCounter", table: "WorkTasks", column: "GoalId", unique: true,
            filter: "[IsGoalCounter] = 1 AND [GoalId] IS NOT NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_WorkTasks_GoalCounter", table: "WorkTasks");
        migrationBuilder.DropColumn(name: "IsGoalCounter", table: "WorkTasks");
    }
}
