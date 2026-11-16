using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Identity.Migrations;

/// <inheritdoc />
public partial class AddUserSessions : Migration
{
    private static readonly string[] UserRevocationIndex = ["UserId", "RevokedAtUtc"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "UserSessions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                LastActivityAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                IdleExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                AbsoluteExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                SecurityStampAtIssue = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RevocationReason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                ConcurrencyStamp = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserSessions", x => x.Id);
                table.CheckConstraint("CK_Sessions_Revocation", "(\"RevokedAtUtc\" IS NULL AND \"RevocationReason\" IS NULL) OR (\"RevokedAtUtc\" IS NOT NULL AND \"RevocationReason\" IS NOT NULL AND \"RevokedAtUtc\" >= \"CreatedAtUtc\" AND \"RevocationReason\" IN ('Logout', 'LogoutAll', 'Deactivated'))");
                table.CheckConstraint("CK_Sessions_Times", "\"CreatedAtUtc\" <= \"LastActivityAtUtc\" AND \"LastActivityAtUtc\" < \"IdleExpiresAtUtc\" AND \"IdleExpiresAtUtc\" <= \"AbsoluteExpiresAtUtc\" AND \"AbsoluteExpiresAtUtc\" <= \"CreatedAtUtc\" + interval '8 hours'");
                table.ForeignKey(
                    name: "FK_UserSessions_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_UserSessions_AbsoluteExpiresAtUtc",
            table: "UserSessions",
            column: "AbsoluteExpiresAtUtc");

        migrationBuilder.CreateIndex(
            name: "IX_UserSessions_UserId_RevokedAtUtc",
            table: "UserSessions",
            columns: UserRevocationIndex);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "UserSessions");
    }
}
