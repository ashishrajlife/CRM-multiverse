using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiverseCRM.Migrations
{
    /// <inheritdoc />
    public partial class AddLeadIntegrations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IntegrationInboundLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<int>(type: "int", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ExternalLeadId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedLeadId = table.Column<int>(type: "int", nullable: true),
                    ProcessingStatus = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RawPayload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IntegrationInboundLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IntegrationInboundLogs_Leads_CreatedLeadId",
                        column: x => x.CreatedLeadId,
                        principalTable: "Leads",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_IntegrationInboundLogs_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TenantIntegrationConfigs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<int>(type: "int", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    WebhookToken = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    WebhookSecret = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    VerifyToken = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    AccessToken = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ExternalAccountId = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    ApiEndpointUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DefaultProjectId = table.Column<int>(type: "int", nullable: true),
                    DefaultStaff = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    DefaultStatus = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DefaultPriority = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    DefaultTags = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    LastSyncedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TenantIntegrationConfigs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TenantIntegrationConfigs_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IntegrationInboundLogs_CreatedLeadId",
                table: "IntegrationInboundLogs",
                column: "CreatedLeadId");

            migrationBuilder.CreateIndex(
                name: "IX_IntegrationInboundLogs_TenantId",
                table: "IntegrationInboundLogs",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_TenantIntegrationConfigs_TenantId",
                table: "TenantIntegrationConfigs",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IntegrationInboundLogs");

            migrationBuilder.DropTable(
                name: "TenantIntegrationConfigs");
        }
    }
}
