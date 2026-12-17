using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TenantPublicBookingOtp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PublicBookingOtpChallenges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestKey = table.Column<Guid>(type: "uuid", nullable: false),
                    PhoneHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SessionHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CodeHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    VerifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FailedAttempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicBookingOtpChallenges", x => x.Id);
                    table.CheckConstraint("CK_PublicBookingOtpChallenges_State", "\"FailedAttempts\" BETWEEN 0 AND 5\nAND (\"VerifiedAt\" IS NULL OR \"CodeHash\" IS NULL AND \"VerifiedAt\" >= \"IssuedAt\")\nAND (\"ConsumedAt\" IS NULL OR \"VerifiedAt\" IS NOT NULL AND \"ConsumedAt\" >= \"VerifiedAt\")");
                });

            migrationBuilder.CreateTable(
                name: "PublicBookingOtpRestoreGate",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    SuspendedUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicBookingOtpRestoreGate", x => x.Id);
                    table.CheckConstraint("CK_PublicBookingOtpRestoreGate_Singleton", " \"Id\" = 1 ");
                });

            migrationBuilder.InsertData(
                table: "PublicBookingOtpRestoreGate",
                columns: new[] { "Id", "SuspendedUntil" },
                values: new object[] { 1, null });

            migrationBuilder.CreateIndex(
                name: "IX_PublicBookingOtpChallenges_IssuedAt",
                table: "PublicBookingOtpChallenges",
                column: "IssuedAt");

            migrationBuilder.CreateIndex(
                name: "IX_PublicBookingOtpChallenges_RequestKey_IssuedAt",
                table: "PublicBookingOtpChallenges",
                columns: new[] { "RequestKey", "IssuedAt" });

            migrationBuilder.Sql("""
                CREATE FUNCTION public.quarantine_restored_booking_otp() RETURNS void
                LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $otp$
                BEGIN
                    PERFORM pg_advisory_xact_lock(710513);
                    UPDATE public."PublicBookingOtpRestoreGate"
                       SET "SuspendedUntil" = GREATEST("SuspendedUntil", clock_timestamp() + interval '24 hours')
                     WHERE "Id" = 1;
                    IF NOT FOUND THEN RAISE EXCEPTION 'Booking OTP restore gate missing'; END IF;
                    UPDATE public."PublicBookingOtpChallenges" SET "CodeHash" = NULL, "VerifiedAt" = NULL
                     WHERE "ConsumedAt" IS NULL AND ("CodeHash" IS NOT NULL OR "VerifiedAt" IS NOT NULL);
                END;
                $otp$;
                REVOKE ALL ON FUNCTION public.quarantine_restored_booking_otp() FROM PUBLIC;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $otp$ BEGIN
                    IF EXISTS (SELECT FROM public."PublicBookingOtpChallenges")
                       OR EXISTS (SELECT FROM public."PublicBookingOtpRestoreGate" WHERE "SuspendedUntil" > clock_timestamp()) THEN
                        RAISE EXCEPTION 'Booking OTP state prevents downgrade';
                    END IF;
                END $otp$;
                DROP FUNCTION public.quarantine_restored_booking_otp();
                """);
            migrationBuilder.DropTable(
                name: "PublicBookingOtpChallenges");

            migrationBuilder.DropTable(
                name: "PublicBookingOtpRestoreGate");
        }
    }
}
