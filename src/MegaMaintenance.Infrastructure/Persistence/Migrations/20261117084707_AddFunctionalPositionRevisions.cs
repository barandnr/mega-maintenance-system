using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddFunctionalPositionRevisions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FunctionalPositions",
            schema: "maintenance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TerminalId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FunctionalPositions", x => x.Id);
                table.UniqueConstraint("AK_FunctionalPositions_TerminalId_Id", x => new { x.TerminalId, x.Id });
                table.CheckConstraint("CK_FunctionalPositions_Id", "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_FunctionalPositions_TerminalId", "\"TerminalId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.ForeignKey(
                    name: "FK_FunctionalPositions_Terminals_TerminalId",
                    column: x => x.TerminalId,
                    principalSchema: "maintenance",
                    principalTable: "Terminals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FunctionalPositionRevisions",
            schema: "maintenance",
            columns: table => new
            {
                TerminalId = table.Column<Guid>(type: "uuid", nullable: false),
                PositionId = table.Column<Guid>(type: "uuid", nullable: false),
                RevisionNumber = table.Column<long>(type: "bigint", nullable: false),
                PreviousRevisionNumber = table.Column<long>(type: "bigint", nullable: true),
                DisplayName = table.Column<string>(type: "text", nullable: false),
                TagNumber = table.Column<string>(type: "text", nullable: true),
                RecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FunctionalPositionRevisions", x => new { x.TerminalId, x.PositionId, x.RevisionNumber });
                table.CheckConstraint("CK_PositionRevisions_DisplayName", "length(btrim(\"DisplayName\", U&'\\0009\\000A\\000B\\000C\\000D\\0020\\0085\\00A0\\1680\\2000\\2001\\2002\\2003\\2004\\2005\\2006\\2007\\2008\\2009\\200A\\2028\\2029\\202F\\205F\\3000')) > 0");
                table.CheckConstraint("CK_PositionRevisions_Sequence", "(\"RevisionNumber\" = 1 AND \"PreviousRevisionNumber\" IS NULL) OR (\"RevisionNumber\" > 1 AND \"PreviousRevisionNumber\" IS NOT NULL AND \"PreviousRevisionNumber\" = \"RevisionNumber\" - 1)");
                table.CheckConstraint("CK_PositionRevisions_TagNumber", "\"TagNumber\" IS NULL OR (length(btrim(\"TagNumber\", U&'\\0009\\000A\\000B\\000C\\000D\\0020\\0085\\00A0\\1680\\2000\\2001\\2002\\2003\\2004\\2005\\2006\\2007\\2008\\2009\\200A\\2028\\2029\\202F\\205F\\3000')) > 0)");
                table.ForeignKey(
                    name: "FK_FunctionalPositionRevisions_FunctionalPositionRevisions_Ter~",
                    columns: x => new { x.TerminalId, x.PositionId, x.PreviousRevisionNumber },
                    principalSchema: "maintenance",
                    principalTable: "FunctionalPositionRevisions",
                    principalColumns: RevisionColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FunctionalPositionRevisions_FunctionalPositions_TerminalId_~",
                    columns: x => new { x.TerminalId, x.PositionId },
                    principalSchema: "maintenance",
                    principalTable: "FunctionalPositions",
                    principalColumns: PositionColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FunctionalPositionRevisions_TerminalId_PositionId_PreviousR~",
            schema: "maintenance",
            table: "FunctionalPositionRevisions",
            columns: PreviousColumns);
        migrationBuilder.Sql(IntegrityAndPrivileges);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException("Position rollback requires explicit approval and a data-preserving plan.");
    }
}
