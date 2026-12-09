using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PropFlow.Modules.Authentication.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UnifyResidentEmailAndDetachNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "profile_email",
                schema: "auth",
                table: "privileged_action_challenges",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "target_email",
                schema: "auth",
                table: "privileged_action_challenges",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "email_change_notice_outbox",
                schema: "auth",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    correlation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    last_error_type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_email_change_notice_outbox", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_email_change_notice_outbox_source_id_event_name",
                schema: "auth",
                table: "email_change_notice_outbox",
                columns: new[] { "source_id", "event_name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_email_change_notice_outbox_status_next_attempt_at",
                schema: "auth",
                table: "email_change_notice_outbox",
                columns: new[] { "status", "next_attempt_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "email_change_notice_outbox",
                schema: "auth");

            migrationBuilder.DropColumn(
                name: "profile_email",
                schema: "auth",
                table: "privileged_action_challenges");

            migrationBuilder.DropColumn(
                name: "target_email",
                schema: "auth",
                table: "privileged_action_challenges");
        }
    }
}
