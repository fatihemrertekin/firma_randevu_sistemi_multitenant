using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TenantPublicBookingAbuse : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SessionHash",
                table: "PublicBookingQuotaEvents",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PublicBookingBlocks",
                columns: table => new
                {
                    Phone = table.Column<string>(type: "character varying(13)", maxLength: 13, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicBookingBlocks", x => x.Phone);
                    table.CheckConstraint("CK_PublicBookingBlocks_Phone", "\"Phone\" ~ '^\\+905[0-9]{9}$'");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_PublicBookingQuotaEvents_SessionHash",
                table: "PublicBookingQuotaEvents",
                sql: "\"SessionHash\" IS NULL OR \"SessionHash\" ~ '^[0-9A-F]{64}$'");

            migrationBuilder.CreateIndex(
                name: "IX_Appointments_CustomerPhone",
                table: "Appointments",
                column: "CustomerPhone",
                filter: "\"Source\" = 'Public'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT FROM public."PublicBookingBlocks")
                        OR EXISTS (SELECT FROM public."PublicBookingQuotaEvents"
                            WHERE "SessionHash" IS NOT NULL AND "OccurredAt" > clock_timestamp() - interval '48 hours') THEN
                        RAISE EXCEPTION 'Active public booking protections prevent downgrade';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "PublicBookingBlocks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PublicBookingQuotaEvents_SessionHash",
                table: "PublicBookingQuotaEvents");

            migrationBuilder.DropIndex(
                name: "IX_Appointments_CustomerPhone",
                table: "Appointments");

            migrationBuilder.DropColumn(
                name: "SessionHash",
                table: "PublicBookingQuotaEvents");
        }
    }
}
