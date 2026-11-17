using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddPhysicalAssetIdentity : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PhysicalAssets",
            schema: "maintenance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DisplayName = table.Column<string>(type: "text", nullable: false),
                Manufacturer = table.Column<string>(type: "text", nullable: true),
                Model = table.Column<string>(type: "text", nullable: true),
                SerialNumber = table.Column<string>(type: "text", nullable: true),
                SerialNumberPresence = table.Column<short>(type: "smallint", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PhysicalAssets", x => x.Id);
                table.CheckConstraint("CK_PhysicalAssets_DisplayName", "length(btrim(\"DisplayName\", U&'\\0009\\000A\\000B\\000C\\000D\\0020\\0085\\00A0\\1680\\2000\\2001\\2002\\2003\\2004\\2005\\2006\\2007\\2008\\2009\\200A\\2028\\2029\\202F\\205F\\3000')) > 0");
                table.CheckConstraint("CK_PhysicalAssets_Id", "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_PhysicalAssets_Manufacturer", "\"Manufacturer\" IS NULL OR (length(btrim(\"Manufacturer\", U&'\\0009\\000A\\000B\\000C\\000D\\0020\\0085\\00A0\\1680\\2000\\2001\\2002\\2003\\2004\\2005\\2006\\2007\\2008\\2009\\200A\\2028\\2029\\202F\\205F\\3000')) > 0)");
                table.CheckConstraint("CK_PhysicalAssets_Model", "\"Model\" IS NULL OR (length(btrim(\"Model\", U&'\\0009\\000A\\000B\\000C\\000D\\0020\\0085\\00A0\\1680\\2000\\2001\\2002\\2003\\2004\\2005\\2006\\2007\\2008\\2009\\200A\\2028\\2029\\202F\\205F\\3000')) > 0)");
                table.CheckConstraint("CK_PhysicalAssets_SerialNumber", "(\"SerialNumberPresence\" = 1 AND \"SerialNumber\" IS NOT NULL AND (length(btrim(\"SerialNumber\", U&'\\0009\\000A\\000B\\000C\\000D\\0020\\0085\\00A0\\1680\\2000\\2001\\2002\\2003\\2004\\2005\\2006\\2007\\2008\\2009\\200A\\2028\\2029\\202F\\205F\\3000')) > 0)) OR (\"SerialNumberPresence\" IN (0,2) AND \"SerialNumber\" IS NULL)");
                table.CheckConstraint("CK_PhysicalAssets_SerialNumberPresence", "\"SerialNumberPresence\" IN (0,1,2)");
            });
        migrationBuilder.Sql(GuardsAndPrivileges);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException("Asset rollback requires explicit approval and a data-preserving plan.");
    }
}
