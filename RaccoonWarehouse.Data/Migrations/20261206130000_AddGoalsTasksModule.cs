using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaccoonWarehouse.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddGoalsTasksModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkGoals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    SuccessCriteria = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    OwnerEmployeeId = table.Column<int>(type: "int", nullable: false),
                    DueDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    Measurement = table.Column<int>(type: "int", nullable: false),
                    TargetValue = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    CurrentValue = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: true),
                    IsArchived = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkGoals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkGoals_Employees_OwnerEmployeeId",
                        column: x => x.OwnerEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkTasks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    GoalId = table.Column<int>(type: "int", nullable: true),
                    ParentTaskId = table.Column<int>(type: "int", nullable: true),
                    AssignedEmployeeId = table.Column<int>(type: "int", nullable: false),
                    ReviewerEmployeeId = table.Column<int>(type: "int", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    DueDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkTasks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkTasks_Employees_AssignedEmployeeId",
                        column: x => x.AssignedEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTasks_Employees_ReviewerEmployeeId",
                        column: x => x.ReviewerEmployeeId,
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTasks_WorkGoals_GoalId",
                        column: x => x.GoalId,
                        principalTable: "WorkGoals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTasks_WorkTasks_ParentTaskId",
                        column: x => x.ParentTaskId,
                        principalTable: "WorkTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkTaskEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TaskId = table.Column<int>(type: "int", nullable: false),
                    AuthorUserId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    FileContent = table.Column<byte[]>(type: "varbinary(max)", maxLength: 5242880, nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkTaskEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkTaskEntries_WorkTasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "WorkTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkTaskNotifications",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TaskId = table.Column<int>(type: "int", nullable: false),
                    RecipientUserId = table.Column<int>(type: "int", nullable: false),
                    Message = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    IsRead = table.Column<bool>(type: "bit", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkTaskNotifications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkTaskNotifications_WorkTasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "WorkTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkGoals_OwnerEmployeeId_IsArchived",
                table: "WorkGoals",
                columns: new[] { "OwnerEmployeeId", "IsArchived" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTaskEntries_TaskId_CreatedDate",
                table: "WorkTaskEntries",
                columns: new[] { "TaskId", "CreatedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTaskNotifications_RecipientUserId_IsRead",
                table: "WorkTaskNotifications",
                columns: new[] { "RecipientUserId", "IsRead" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTaskNotifications_TaskId",
                table: "WorkTaskNotifications",
                column: "TaskId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_AssignedEmployeeId_Status_DueDate",
                table: "WorkTasks",
                columns: new[] { "AssignedEmployeeId", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_GoalId",
                table: "WorkTasks",
                column: "GoalId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_ParentTaskId",
                table: "WorkTasks",
                column: "ParentTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_ReviewerEmployeeId",
                table: "WorkTasks",
                column: "ReviewerEmployeeId");
            migrationBuilder.Sql(@"IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WHERE [Key] = N'EnableGoalsTasksModule')
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES (N'EnableGoalsTasksModule', N'False', N'Enable or disable Goals and Tasks.', SYSUTCDATETIME(), SYSUTCDATETIME());

INSERT INTO dbo.PermissionGroupPermissions (PermissionGroupId, AreaKey, [Level], CreatedDate, UpdatedDate)
SELECT g.Id, a.AreaKey, 3, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM dbo.PermissionGroups g
CROSS JOIN (VALUES (N'GoalsTasks'), (N'GoalsTasks.Goals'), (N'GoalsTasks.TeamTasks'), (N'GoalsTasks.MyTasks')) a(AreaKey)
WHERE g.IsProtectedAdministrator = 1 AND g.IsActive = 1
AND NOT EXISTS (SELECT 1 FROM dbo.PermissionGroupPermissions p WHERE p.PermissionGroupId = g.Id AND p.AreaKey = a.AreaKey);
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkTaskNotifications");

            migrationBuilder.DropTable(
                name: "WorkTaskEntries");

            migrationBuilder.DropTable(
                name: "WorkTasks");

            migrationBuilder.DropTable(
                name: "WorkGoals");
        }
    }
}
