using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialMaintenanceCore : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "maintenance");

        migrationBuilder.CreateTable(
            name: "Organizations",
            schema: "maintenance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DisplayName = table.Column<string>(type: "text", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Organizations", x => x.Id);
                table.CheckConstraint("CK_Organizations_DisplayName", "length(btrim(\"DisplayName\", U&'\\0009\\000A\\000B\\000C\\000D\\0020\\0085\\00A0\\1680\\2000\\2001\\2002\\2003\\2004\\2005\\2006\\2007\\2008\\2009\\200A\\2028\\2029\\202F\\205F\\3000')) > 0");
                table.CheckConstraint("CK_Organizations_Id", "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid");
            });

        migrationBuilder.CreateTable(
            name: "Terminals",
            schema: "maintenance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DisplayName = table.Column<string>(type: "text", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Terminals", x => x.Id);
                table.CheckConstraint("CK_Terminals_DisplayName", "length(btrim(\"DisplayName\", U&'\\0009\\000A\\000B\\000C\\000D\\0020\\0085\\00A0\\1680\\2000\\2001\\2002\\2003\\2004\\2005\\2006\\2007\\2008\\2009\\200A\\2028\\2029\\202F\\205F\\3000')) > 0");
                table.CheckConstraint("CK_Terminals_Id", "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid");
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Removing persistent identities requires a separately approved data-preserving plan.
        throw new NotSupportedException("Maintenance core rollback requires explicit approval and a data-preserving plan.");
    }
}
