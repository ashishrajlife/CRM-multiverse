using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiverseCRM.Migrations
{
    /// <inheritdoc />
    public partial class AddBrokerAndMultiProjectProperty : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "BrokerAmount",
                table: "Deals",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BrokerName",
                table: "Deals",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "BrokerPercent",
                table: "Deals",
                type: "decimal(5,2)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DealProjects",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DealId = table.Column<int>(type: "int", nullable: false),
                    ProjectId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DealProjects", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DealProjects_Deals_DealId",
                        column: x => x.DealId,
                        principalTable: "Deals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DealProjects_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DealProperties",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DealId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DealProperties", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DealProperties_Deals_DealId",
                        column: x => x.DealId,
                        principalTable: "Deals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DealProperties_Properties_PropertyId",
                        column: x => x.PropertyId,
                        principalTable: "Properties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DealProjects_DealId_ProjectId",
                table: "DealProjects",
                columns: new[] { "DealId", "ProjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DealProjects_ProjectId",
                table: "DealProjects",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_DealProperties_DealId_PropertyId",
                table: "DealProperties",
                columns: new[] { "DealId", "PropertyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DealProperties_PropertyId",
                table: "DealProperties",
                column: "PropertyId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DealProjects");

            migrationBuilder.DropTable(
                name: "DealProperties");

            migrationBuilder.DropColumn(
                name: "BrokerAmount",
                table: "Deals");

            migrationBuilder.DropColumn(
                name: "BrokerName",
                table: "Deals");

            migrationBuilder.DropColumn(
                name: "BrokerPercent",
                table: "Deals");
        }
    }
}
