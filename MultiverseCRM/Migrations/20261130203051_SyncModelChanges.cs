using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MultiverseCRM.Migrations
{
    /// <inheritdoc />
    public partial class SyncModelChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        migrationBuilder.Sql("IF OBJECT_ID(N'[LeadSourceLogs]', N'U') IS NOT NULL DROP TABLE [LeadSourceLogs];");
        migrationBuilder.Sql("IF OBJECT_ID(N'[SheetRowHashes]', N'U') IS NOT NULL DROP TABLE [SheetRowHashes];");
        migrationBuilder.Sql("IF OBJECT_ID(N'[LeadSourceSyncStates]', N'U') IS NOT NULL DROP TABLE [LeadSourceSyncStates];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LeadSourceLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LeadId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExternalId = table.Column<string>(type: "nvarchar(450)", nullable: true),
                    RawPayload = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(450)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeadSourceLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LeadSourceLogs_Leads_LeadId",
                        column: x => x.LeadId,
                        principalTable: "Leads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LeadSourceSyncStates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    LastError = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    LastErrorAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastSyncAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Source = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    TotalCreated = table.Column<int>(type: "int", nullable: false),
                    TotalErrors = table.Column<int>(type: "int", nullable: false),
                    TotalFetched = table.Column<int>(type: "int", nullable: false),
                    TotalSkipped = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeadSourceSyncStates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SheetRowHashes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Hash = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Phone = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowNumber = table.Column<int>(type: "int", nullable: false),
                    SeenAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SpreadsheetId = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SheetRowHashes", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LeadSourceLogs_LeadId",
                table: "LeadSourceLogs",
                column: "LeadId");

            migrationBuilder.CreateIndex(
                name: "IX_LeadSourceLogs_Source_ExternalId",
                table: "LeadSourceLogs",
                columns: new[] { "Source", "ExternalId" });

            migrationBuilder.CreateIndex(
                name: "IX_LeadSourceSyncStates_Source",
                table: "LeadSourceSyncStates",
                column: "Source",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SheetRowHashes_Hash",
                table: "SheetRowHashes",
                column: "Hash",
                unique: true);
        }
    }
}
