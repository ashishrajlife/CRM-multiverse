using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace MultiverseCRM.Migrations
{
    /// <inheritdoc />
    public partial class Add_Quotation_Permission : Migration
    {
        /// <inheritdoc />
       protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ═══ Idempotent insert — Id hardcode nahi, auto-generate ═══
            migrationBuilder.Sql(@"
                IF NOT EXISTS (SELECT 1 FROM Permissions WHERE [Key] = 'quotations.view')
                    INSERT INTO Permissions ([Key], [Description]) VALUES ('quotations.view', 'View quotations');
                
                IF NOT EXISTS (SELECT 1 FROM Permissions WHERE [Key] = 'quotations.manage')
                    INSERT INTO Permissions ([Key], [Description]) VALUES ('quotations.manage', 'Create/edit/delete quotations');
                
                IF NOT EXISTS (SELECT 1 FROM Permissions WHERE [Key] = 'quotations.approve')
                    INSERT INTO Permissions ([Key], [Description]) VALUES ('quotations.approve', 'Approve/reject quotations');
            ");
        }
        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DELETE FROM Permissions WHERE [Key] IN ('quotations.view', 'quotations.manage', 'quotations.approve');
            ");
        }
    }
}
