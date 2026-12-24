using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaccoonWarehouse.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountingPostingMappings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AccountingPostingMappings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OperationKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    FiscalYearId = table.Column<int>(type: "int", nullable: true),
                    AccountId = table.Column<int>(type: "int", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountingPostingMappings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccountingPostingMappings_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AccountingPostingMappings_FiscalYears_FiscalYearId",
                        column: x => x.FiscalYearId,
                        principalTable: "FiscalYears",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProductUnitBarcode",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductUnitId = table.Column<int>(type: "int", nullable: false),
                    Barcode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NormalizedBarcode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductUnitBarcode", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductUnitBarcode_ProductUnit_ProductUnitId",
                        column: x => x.ProductUnitId,
                        principalTable: "ProductUnit",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccountingPostingMappings_AccountId",
                table: "AccountingPostingMappings",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountingPostingMappings_FiscalYearId_OperationKey",
                table: "AccountingPostingMappings",
                columns: new[] { "FiscalYearId", "OperationKey" },
                unique: true,
                filter: "[FiscalYearId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProductUnitBarcode_NormalizedBarcode",
                table: "ProductUnitBarcode",
                column: "NormalizedBarcode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductUnitBarcode_ProductUnitId_NormalizedBarcode",
                table: "ProductUnitBarcode",
                columns: new[] { "ProductUnitId", "NormalizedBarcode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccountingPostingMappings");

            migrationBuilder.DropTable(
                name: "ProductUnitBarcode");
        }
    }
}
