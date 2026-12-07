using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiverseCRM.Migrations
{
    /// <inheritdoc />
    public partial class Fix_Property_Decimal_And_Quotation_Models : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "DealId",
                table: "Quotations",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<decimal>(
                name: "AreaSqft",
                table: "Quotations",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BHK",
                table: "Quotations",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LeadId",
                table: "Quotations",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Location",
                table: "Quotations",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentPlan",
                table: "Quotations",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProjectName",
                table: "Quotations",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PropertyType",
                table: "Quotations",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UnitNumber",
                table: "Quotations",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Quotations_LeadId",
                table: "Quotations",
                column: "LeadId");

            migrationBuilder.AddForeignKey(
                name: "FK_Quotations_Leads_LeadId",
                table: "Quotations",
                column: "LeadId",
                principalTable: "Leads",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Quotations_Leads_LeadId",
                table: "Quotations");

            migrationBuilder.DropIndex(
                name: "IX_Quotations_LeadId",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "AreaSqft",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "BHK",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "LeadId",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "Location",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "PaymentPlan",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "ProjectName",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "PropertyType",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "UnitNumber",
                table: "Quotations");

            migrationBuilder.AlterColumn<int>(
                name: "DealId",
                table: "Quotations",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}
