using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Operator.Control.Migrations
{
    /// <inheritdoc />
    public partial class InitialOperatorControl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "control");

            migrationBuilder.CreateTable(
                name: "Servers",
                schema: "control",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CoolifyServerUuid = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ManagementReference = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    EnabledForProvisioning = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Servers", x => x.Id);
                    table.CheckConstraint("CK_Servers_Code", "\"Code\" COLLATE \"C\" ~ '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$'");
                    table.CheckConstraint("CK_Servers_CoolifyServerUuid", " \"CoolifyServerUuid\" COLLATE \"C\" ~ '^[A-Za-z0-9][A-Za-z0-9-]{0,79}$' ");
                    table.CheckConstraint("CK_Servers_ManagementReference", "\"ManagementReference\" COLLATE \"C\" ~ '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$'");
                    table.CheckConstraint("CK_Servers_Name", "btrim(\"DisplayName\") <> ''");
                });

            migrationBuilder.CreateTable(
                name: "Installations",
                schema: "control",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ServerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Domain = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SubscriptionTargetId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Installations", x => x.Id);
                    table.CheckConstraint("CK_Installations_Code", "\"Code\" COLLATE \"C\" ~ '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$'");
                    table.CheckConstraint("CK_Installations_Domain", "\"Domain\" COLLATE \"C\" ~ '^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\\.)+([a-z]([a-z0-9-]{0,61}[a-z0-9])?)$'");
                    table.CheckConstraint("CK_Installations_Name", "btrim(\"DisplayName\") <> ''");
                    table.CheckConstraint("CK_Installations_Status", " \"Status\" = 'Draft' ");
                    table.CheckConstraint("CK_Installations_SubscriptionTargetId", " \"SubscriptionTargetId\" COLLATE \"C\" ~ '^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$' ");
                    table.ForeignKey(
                        name: "FK_Installations_Servers_ServerId",
                        column: x => x.ServerId,
                        principalSchema: "control",
                        principalTable: "Servers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OperationAuditLogs",
                schema: "control",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OperatorId = table.Column<Guid>(type: "uuid", nullable: false),
                    InstallationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Operation = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    Outcome = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CorrelationId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OperationAuditLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OperationAuditLogs_Installations_InstallationId",
                        column: x => x.InstallationId,
                        principalSchema: "control",
                        principalTable: "Installations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Installations_ServerId",
                schema: "control",
                table: "Installations",
                column: "ServerId");

            migrationBuilder.CreateIndex(
                name: "UX_Installations_Code",
                schema: "control",
                table: "Installations",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Installations_Domain",
                schema: "control",
                table: "Installations",
                column: "Domain",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Installations_SubscriptionTargetId",
                schema: "control",
                table: "Installations",
                column: "SubscriptionTargetId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OperationAuditLogs_InstallationId",
                schema: "control",
                table: "OperationAuditLogs",
                column: "InstallationId");

            migrationBuilder.CreateIndex(
                name: "IX_Servers_Code",
                schema: "control",
                table: "Servers",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Servers_ManagementReference_CoolifyServerUuid",
                schema: "control",
                table: "Servers",
                columns: new[] { "ManagementReference", "CoolifyServerUuid" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Envanter tabloları korunur. Geri dönüş için önceki Operatör imajını kullanın.");
        }
    }
}
