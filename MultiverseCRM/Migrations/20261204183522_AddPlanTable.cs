using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace MultiverseCRM.Migrations
{
    /// <inheritdoc />
    public partial class AddPlanTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
{
    // ─── 1. Plans table banao ───────────────────────────
    migrationBuilder.CreateTable(
        name: "Plans",
        columns: table => new
        {
            Id = table.Column<int>(type: "int", nullable: false)
                .Annotation("SqlServer:Identity", "1, 1"),
            Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
            Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
            Price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
            MaxUsers = table.Column<int>(type: "int", nullable: false),
            MaxLeads = table.Column<int>(type: "int", nullable: false),
            FeaturesJson = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
            IsActive = table.Column<bool>(type: "bit", nullable: false),
            SortOrder = table.Column<int>(type: "int", nullable: false),
            CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
        },
        constraints: table =>
        {
            table.PrimaryKey("PK_Plans", x => x.Id);
        });

    // ─── 2. Plans seed karo ─────────────────────────────
    migrationBuilder.InsertData(
        table: "Plans",
        columns: new[] { "Id", "CreatedAt", "Description", "FeaturesJson", "IsActive", "MaxLeads", "MaxUsers", "Name", "Price", "SortOrder" },
        values: new object[,]
        {
            { 1, new DateTime(2025, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "14-day free trial", null, true, 50, 2, "Trial", 0m, 1 },
            { 2, new DateTime(2025, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "For small teams", null, true, 500, 5, "Standard", 999m, 2 },
            { 3, new DateTime(2025, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "For growing businesses", null, true, 5000, 20, "Pro", 2999m, 3 },
            { 4, new DateTime(2025, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Unlimited everything", null, true, 999999, 100, "Premium", 9999m, 4 }
        });

    // ─── 3. PlanId column NULLABLE add karo ─────────────
    migrationBuilder.AddColumn<int>(
        name: "PlanId",
        table: "Tenants",
        type: "int",
        nullable: true);   // ← NULLABLE

    // ─── 4. Backfill — sab tenants ko Standard (Id=2) ───
    migrationBuilder.Sql("UPDATE Tenants SET PlanId = 2 WHERE PlanId IS NULL");

    // ─── 5. Ab NOT NULL karo ────────────────────────────
    migrationBuilder.AlterColumn<int>(
        name: "PlanId",
        table: "Tenants",
        type: "int",
        nullable: false,
        defaultValue: 2,
        oldClrType: typeof(int),
        oldType: "int",
        oldNullable: true);

    // ─── 6. Roles.Description add karo ──────────────────
    migrationBuilder.AddColumn<string>(
        name: "Description",
        table: "Roles",
        type: "nvarchar(200)",
        maxLength: 200,
        nullable: true);

    // ─── 7. Index + FK ──────────────────────────────────
    migrationBuilder.CreateIndex(
        name: "IX_Tenants_PlanId",
        table: "Tenants",
        column: "PlanId");

    migrationBuilder.CreateIndex(
        name: "IX_Plans_Name",
        table: "Plans",
        column: "Name",
        unique: true);

    migrationBuilder.AddForeignKey(
        name: "FK_Tenants_Plans_PlanId",
        table: "Tenants",
        column: "PlanId",
        principalTable: "Plans",
        principalColumn: "Id",
        onDelete: ReferentialAction.Restrict);

    // ─── 8. Purana Plan string drop karo ────────────────
    migrationBuilder.DropColumn(
        name: "Plan",
        table: "Tenants");
}
        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Tenants_Plans_PlanId",
                table: "Tenants");

            migrationBuilder.DropTable(
                name: "Plans");

            migrationBuilder.DropIndex(
                name: "IX_Tenants_PlanId",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "PlanId",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "Roles");

            migrationBuilder.AddColumn<string>(
                name: "Plan",
                table: "Tenants",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");
        }
    }
}
