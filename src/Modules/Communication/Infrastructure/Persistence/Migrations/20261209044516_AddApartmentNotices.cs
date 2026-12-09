using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PropFlow.Modules.Communication.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddApartmentNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "apartment_notices",
                schema: "communication",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    apartment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    floor_number = table.Column<int>(type: "integer", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    content = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    sender_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sender_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    snapshot_json = table.Column<string>(type: "jsonb", nullable: false),
                    time_zone_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_apartment_notices", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "apartment_notice_recipients",
                schema: "communication",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    notice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    resident_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notification_id = table.Column<Guid>(type: "uuid", nullable: false),
                    protected_email = table.Column<string>(type: "text", nullable: false),
                    email_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    email_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    email_reason = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_apartment_notice_recipients", x => x.id);
                    table.ForeignKey(
                        name: "FK_apartment_notice_recipients_apartment_notices_notice_id",
                        column: x => x.notice_id,
                        principalSchema: "communication",
                        principalTable: "apartment_notices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_apartment_notice_recipients_notifications_notification_id",
                        column: x => x.notification_id,
                        principalSchema: "communication",
                        principalTable: "notifications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_apartment_notice_recipients_email_status_next_attempt_at",
                schema: "communication",
                table: "apartment_notice_recipients",
                columns: new[] { "email_status", "next_attempt_at" });

            migrationBuilder.CreateIndex(
                name: "IX_apartment_notice_recipients_notice_id_user_id",
                schema: "communication",
                table: "apartment_notice_recipients",
                columns: new[] { "notice_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_apartment_notice_recipients_notification_id",
                schema: "communication",
                table: "apartment_notice_recipients",
                column: "notification_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_apartment_notices_apartment_id_published_at",
                schema: "communication",
                table: "apartment_notices",
                columns: new[] { "apartment_id", "published_at" });

            migrationBuilder.CreateIndex(
                name: "IX_apartment_notices_code",
                schema: "communication",
                table: "apartment_notices",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_apartment_notices_sender_user_id_request_id",
                schema: "communication",
                table: "apartment_notices",
                columns: new[] { "sender_user_id", "request_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "apartment_notice_recipients",
                schema: "communication");

            migrationBuilder.DropTable(
                name: "apartment_notices",
                schema: "communication");
        }
    }
}
