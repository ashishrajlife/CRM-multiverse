using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiverseCRM.Migrations
{
    /// <inheritdoc />
    public partial class syncing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Properties_Leads_LeadId",
                table: "Properties");

            migrationBuilder.DropIndex(
                name: "IX_Properties_LeadId",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "LeadId",
                table: "Properties");

            migrationBuilder.AddColumn<string>(
                name: "ProjectIds",
                table: "Leads",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Properties",
                table: "Leads",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PropertyIds",
                table: "Leads",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LeadProperty",
                columns: table => new
                {
                    LeadId = table.Column<int>(type: "int", nullable: false),
                    PropertiesBookedId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeadProperty", x => new { x.LeadId, x.PropertiesBookedId });
                    table.ForeignKey(
                        name: "FK_LeadProperty_Leads_LeadId",
                        column: x => x.LeadId,
                        principalTable: "Leads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LeadProperty_Properties_PropertiesBookedId",
                        column: x => x.PropertiesBookedId,
                        principalTable: "Properties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LeadProperty_PropertiesBookedId",
                table: "LeadProperty",
                column: "PropertiesBookedId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LeadProperty");

            migrationBuilder.DropColumn(
                name: "ProjectIds",
                table: "Leads");

            migrationBuilder.DropColumn(
                name: "Properties",
                table: "Leads");

            migrationBuilder.DropColumn(
                name: "PropertyIds",
                table: "Leads");

            migrationBuilder.AddColumn<int>(
                name: "LeadId",
                table: "Properties",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Properties_LeadId",
                table: "Properties",
                column: "LeadId");

            migrationBuilder.AddForeignKey(
                name: "FK_Properties_Leads_LeadId",
                table: "Properties",
                column: "LeadId",
                principalTable: "Leads",
                principalColumn: "Id");
        }
    }
}
