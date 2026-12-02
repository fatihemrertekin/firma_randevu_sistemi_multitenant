using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TenantServerSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TenantSessions",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsChallenge = table.Column<bool>(type: "boolean", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProofHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TenantSessions", x => new { x.TenantId, x.FamilyId, x.IsChallenge });
                    table.CheckConstraint("CK_TenantSessions_Lifetime", "isfinite(\"IssuedAt\") AND isfinite(\"ExpiresAt\") AND \"IssuedAt\" < \"ExpiresAt\" AND (\"RevokedAt\" IS NULL OR isfinite(\"RevokedAt\"))");
                    table.CheckConstraint("CK_TenantSessions_Proof", "\"ProofHash\" ~ '^[0-9A-F]{64}$' AND \"Version\" > 0");
                    table.ForeignKey(
                        name: "FK_TenantSessions_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TenantSessions_ExpiresAt",
                table: "TenantSessions",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_TenantSessions_SessionId",
                table: "TenantSessions",
                column: "SessionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TenantSessions_UserId",
                table: "TenantSessions",
                column: "UserId");

            // Existing single-tenant roles do not use the tenant session authority.
            // The identifier comes from the migration role's tenant owner, never from request data.
            migrationBuilder.Sql("""
                REVOKE ALL ON TABLE public."TenantSessions" FROM PUBLIC;
                DO $session_grants$
                DECLARE runtime_role text;
                BEGIN
                    IF current_user ~ '^mt07_owner_[0-9a-f]{32}$' AND current_database() =
                            regexp_replace(current_user, '^mt07_owner_', 'firma_randevu_mt_tenant_') THEN
                        runtime_role := regexp_replace(current_user, '^mt07_owner_', 'mt07_runtime_');
                    END IF;
                    IF runtime_role IS NOT NULL THEN
                        EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public."TenantSessions" TO %I', runtime_role);
                    END IF;
                END;
                $session_grants$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TenantSessions");
        }
    }
}
