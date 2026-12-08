using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiverseCRM.Migrations
{
    /// <inheritdoc />
    public partial class SetNullOnLeadDelete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_IntegrationInboundLogs_Leads_CreatedLeadId",
                table: "IntegrationInboundLogs");

            migrationBuilder.AddForeignKey(
                name: "FK_IntegrationInboundLogs_Leads_CreatedLeadId",
                table: "IntegrationInboundLogs",
                column: "CreatedLeadId",
                principalTable: "Leads",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_IntegrationInboundLogs_Leads_CreatedLeadId",
                table: "IntegrationInboundLogs");

            migrationBuilder.AddForeignKey(
                name: "FK_IntegrationInboundLogs_Leads_CreatedLeadId",
                table: "IntegrationInboundLogs",
                column: "CreatedLeadId",
                principalTable: "Leads",
                principalColumn: "Id");
        }
    }
}
