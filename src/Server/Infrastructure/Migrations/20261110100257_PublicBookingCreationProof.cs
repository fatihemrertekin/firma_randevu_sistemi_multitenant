using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PublicBookingCreationProof : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CreationProofHash",
                table: "PublicAppointmentAccesses",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN IF EXISTS(SELECT 1 FROM "PublicAppointmentAccesses" WHERE "CreationProofHash" IS NOT NULL)
                THEN RAISE EXCEPTION 'P13 access proof exists; preserve schema on application rollback'; END IF; END $$;
                """);
            migrationBuilder.DropColumn(
                name: "CreationProofHash",
                table: "PublicAppointmentAccesses");
        }
    }
}
