using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace MultiverseCRM.Migrations
{
    /// <inheritdoc />
    public partial class AddAdsProductionMetricsAndWebhooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LastSyncError",
                table: "AdAccounts",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WebhookToken",
                table: "AdAccounts",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "AdMetricLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<int>(type: "int", nullable: false),
                    AdItemId = table.Column<int>(type: "int", nullable: false),
                    MetricDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Spend = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Impressions = table.Column<int>(type: "int", nullable: false),
                    Clicks = table.Column<int>(type: "int", nullable: false),
                    PlatformLeads = table.Column<int>(type: "int", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdMetricLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdMetricLogs_AdItems_AdItemId",
                        column: x => x.AdItemId,
                        principalTable: "AdItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Id", "Description", "Key" },
                values: new object[,]
                {
                    { 19, "View ads and performance", "ads.view" },
                    { 20, "Manage ad accounts, ads, and spend logs", "ads.manage" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdAccounts_WebhookToken",
                table: "AdAccounts",
                column: "WebhookToken",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AdMetricLogs_AdItemId",
                table: "AdMetricLogs",
                column: "AdItemId");

            migrationBuilder.CreateIndex(
                name: "IX_AdMetricLogs_TenantId_AdItemId_MetricDate",
                table: "AdMetricLogs",
                columns: new[] { "TenantId", "AdItemId", "MetricDate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdMetricLogs");

            migrationBuilder.DropIndex(
                name: "IX_AdAccounts_WebhookToken",
                table: "AdAccounts");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: 19);

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: 20);

            migrationBuilder.DropColumn(
                name: "LastSyncError",
                table: "AdAccounts");

            migrationBuilder.DropColumn(
                name: "WebhookToken",
                table: "AdAccounts");
        }
    }
}
