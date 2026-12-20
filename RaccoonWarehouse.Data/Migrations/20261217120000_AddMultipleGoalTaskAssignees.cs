using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaccoonWarehouse.Data.Migrations;

public partial class AddMultipleGoalTaskAssignees : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("WorkGoalOwners", table => new
        {
            GoalId = table.Column<int>(type: "int", nullable: false),
            EmployeeId = table.Column<int>(type: "int", nullable: false),
            Id = table.Column<int>(type: "int", nullable: false),
            CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
            UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_WorkGoalOwners", x => new { x.GoalId, x.EmployeeId });
            table.ForeignKey("FK_WorkGoalOwners_WorkGoals_GoalId", x => x.GoalId, "WorkGoals", "Id", onDelete: ReferentialAction.Cascade);
            table.ForeignKey("FK_WorkGoalOwners_Employees_EmployeeId", x => x.EmployeeId, "Employees", "Id", onDelete: ReferentialAction.Restrict);
        });
        migrationBuilder.CreateTable("WorkTaskAssignees", table => new
        {
            TaskId = table.Column<int>(type: "int", nullable: false),
            EmployeeId = table.Column<int>(type: "int", nullable: false),
            Id = table.Column<int>(type: "int", nullable: false),
            CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
            UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_WorkTaskAssignees", x => new { x.TaskId, x.EmployeeId });
            table.ForeignKey("FK_WorkTaskAssignees_WorkTasks_TaskId", x => x.TaskId, "WorkTasks", "Id", onDelete: ReferentialAction.Cascade);
            table.ForeignKey("FK_WorkTaskAssignees_Employees_EmployeeId", x => x.EmployeeId, "Employees", "Id", onDelete: ReferentialAction.Restrict);
        });
        migrationBuilder.Sql("INSERT INTO WorkGoalOwners (GoalId, EmployeeId, Id, CreatedDate, UpdatedDate) SELECT Id, OwnerEmployeeId, 0, CreatedDate, UpdatedDate FROM WorkGoals");
        migrationBuilder.Sql("INSERT INTO WorkTaskAssignees (TaskId, EmployeeId, Id, CreatedDate, UpdatedDate) SELECT Id, AssignedEmployeeId, 0, CreatedDate, UpdatedDate FROM WorkTasks");
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("WorkTaskAssignees");
        migrationBuilder.DropTable("WorkGoalOwners");
    }
}
