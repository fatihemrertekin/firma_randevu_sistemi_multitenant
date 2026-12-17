using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TenantPublicBookingLookup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Purpose",
                table: "PublicBookingOtpChallenges",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Booking");

            migrationBuilder.CreateTable(
                name: "PublicBookingLookupSessions",
                columns: table => new
                {
                    Hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PhoneHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PreviousPhoneHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicBookingLookupSessions", x => x.Hash);
                    table.CheckConstraint("CK_PublicBookingLookupSessions_Bounds", "\"Hash\" ~ '^[0-9A-F]{64}$' AND \"PhoneHash\" ~ '^[0-9A-F]{64}$'\nAND (\"PreviousPhoneHash\" IS NULL OR \"PreviousPhoneHash\" ~ '^[0-9A-F]{64}$')\nAND isfinite(\"CreatedAt\") AND \"ExpiresAt\" > \"CreatedAt\" AND \"ExpiresAt\" <= \"CreatedAt\" + interval '15 minutes'\nAND (\"RevokedAt\" IS NULL OR \"RevokedAt\" >= \"CreatedAt\")");
                });

            migrationBuilder.CreateIndex(
                name: "IX_PublicBookingOtpChallenges_PhoneHash_ConsumedAt",
                table: "PublicBookingOtpChallenges",
                columns: new[] { "PhoneHash", "ConsumedAt" },
                filter: "\"Purpose\" = 'Booking' AND \"ConsumedAt\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PublicBookingOtpChallenges_Purpose",
                table: "PublicBookingOtpChallenges",
                sql: "\"Purpose\" IN ('Booking', 'MyAppointments')");

            migrationBuilder.CreateIndex(
                name: "IX_PublicBookingLookupSessions_ExpiresAt",
                table: "PublicBookingLookupSessions",
                column: "ExpiresAt");

            migrationBuilder.Sql("""
                CREATE FUNCTION public.revoke_restored_booking_lookup_sessions() RETURNS void
                LANGUAGE sql SET search_path=pg_catalog AS $restore$
                    UPDATE public."PublicBookingLookupSessions" SET "RevokedAt"=greatest(clock_timestamp(),"CreatedAt")
                    WHERE "RevokedAt" IS NULL;
                $restore$;
                REVOKE ALL ON FUNCTION public.revoke_restored_booking_lookup_sessions() FROM PUBLIC;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$ BEGIN
                    IF EXISTS (SELECT FROM public."PublicBookingLookupSessions")
                        OR EXISTS (SELECT FROM public."PublicBookingOtpChallenges" WHERE "Purpose"<>'Booking') THEN
                        RAISE EXCEPTION 'Booking lookup state prevents downgrade';
                    END IF;
                END $guard$;
                DROP FUNCTION public.revoke_restored_booking_lookup_sessions();
                """);
            migrationBuilder.DropTable(
                name: "PublicBookingLookupSessions");

            migrationBuilder.DropIndex(
                name: "IX_PublicBookingOtpChallenges_PhoneHash_ConsumedAt",
                table: "PublicBookingOtpChallenges");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PublicBookingOtpChallenges_Purpose",
                table: "PublicBookingOtpChallenges");

            migrationBuilder.DropColumn(
                name: "Purpose",
                table: "PublicBookingOtpChallenges");
        }
    }
}
