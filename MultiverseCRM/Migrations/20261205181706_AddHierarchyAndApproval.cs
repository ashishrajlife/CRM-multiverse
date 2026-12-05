using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace MultiverseCRM.Migrations
{
    /// <inheritdoc />
    public partial class AddHierarchyAndApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Designation",
                table: "Users",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReportsToUserId",
                table: "Users",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataScope",
                table: "Roles",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "Level",
                table: "Roles",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ApprovalStatus",
                table: "Deals",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAt",
                table: "Deals",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovedBy",
                table: "Deals",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                table: "Deals",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Id", "Description", "Key" },
                values: new object[,]
                {
                    { 10, "Assign leads to team", "leads.assign" },
                    { 11, "Approve deals", "deals.approve" },
                    { 12, "View reports", "reports.view" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_ReportsToUserId",
                table: "Users",
                column: "ReportsToUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Deals_ApprovalStatus",
                table: "Deals",
                column: "ApprovalStatus");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Users_ReportsToUserId",
                table: "Users",
                column: "ReportsToUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction); 
            
            migrationBuilder.Sql(@"
            UPDATE Roles SET Level = 1, DataScope = 'All' WHERE Name = 'Admin';
            UPDATE Roles SET Level = 2, DataScope = 'Team' WHERE Name = 'Manager';
            UPDATE Roles SET Level = 3, DataScope = 'Own' WHERE Name IN ('Telecaller', 'Sales Executive', 'Receptionist');
            UPDATE Roles SET Level = 3, DataScope = 'Own' WHERE Level = 0 OR DataScope = '';

            UPDATE Deals SET ApprovalStatus = 'Approved' WHERE ApprovalStatus = 'Pending' OR ApprovalStatus IS NULL;
        ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Users_ReportsToUserId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_ReportsToUserId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Deals_ApprovalStatus",
                table: "Deals");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: 10);

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: 11);

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: 12);

            migrationBuilder.DropColumn(
                name: "Designation",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ReportsToUserId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DataScope",
                table: "Roles");

            migrationBuilder.DropColumn(
                name: "Level",
                table: "Roles");

            migrationBuilder.DropColumn(
                name: "ApprovalStatus",
                table: "Deals");

            migrationBuilder.DropColumn(
                name: "ApprovedAt",
                table: "Deals");

            migrationBuilder.DropColumn(
                name: "ApprovedBy",
                table: "Deals");

            migrationBuilder.DropColumn(
                name: "RejectionReason",
                table: "Deals");
        }
    }
}
