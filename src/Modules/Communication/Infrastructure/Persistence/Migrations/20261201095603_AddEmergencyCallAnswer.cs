using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PropFlow.Modules.Communication.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEmergencyCallAnswer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_emergency_calls_ManagerUserId",
                schema: "communication",
                table: "emergency_calls");

            migrationBuilder.DropCheckConstraint(
                name: "ck_emergency_call_state",
                schema: "communication",
                table: "emergency_calls");

            migrationBuilder.CreateIndex(
                name: "IX_emergency_calls_ManagerUserId",
                schema: "communication",
                table: "emergency_calls",
                column: "ManagerUserId",
                unique: true,
                filter: "\"Status\" IN ('RINGING','CONNECTING','CONNECTED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_emergency_call_state",
                schema: "communication",
                table: "emergency_calls",
                sql: "\"Status\" IN ('WAITING','RINGING','CONNECTING','CONNECTED','ENDED') AND ((\"Status\" = 'ENDED') = (\"EndedAt\" IS NOT NULL)) AND (\"Status\" NOT IN ('RINGING','CONNECTING','CONNECTED') OR (\"ManagerUserId\" IS NOT NULL AND \"ManagerConnectionId\" IS NOT NULL)) AND \"Revision\" > 0");

            migrationBuilder.Sql("""
                UPDATE communication.emergency_calls
                SET "Status" = 'RINGING',
                    "Revision" = "Revision" + 1,
                    "ResidentMediaConnected" = FALSE,
                    "ManagerMediaConnected" = FALSE
                WHERE "Status" = 'CONNECTING' AND "ConnectedAt" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE communication.emergency_calls
                SET "Status" = 'CONNECTING'
                WHERE "Status" = 'RINGING';
                """);

            migrationBuilder.DropIndex(
                name: "IX_emergency_calls_ManagerUserId",
                schema: "communication",
                table: "emergency_calls");

            migrationBuilder.DropCheckConstraint(
                name: "ck_emergency_call_state",
                schema: "communication",
                table: "emergency_calls");

            migrationBuilder.CreateIndex(
                name: "IX_emergency_calls_ManagerUserId",
                schema: "communication",
                table: "emergency_calls",
                column: "ManagerUserId",
                unique: true,
                filter: "\"Status\" IN ('CONNECTING','CONNECTED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_emergency_call_state",
                schema: "communication",
                table: "emergency_calls",
                sql: "\"Status\" IN ('WAITING','CONNECTING','CONNECTED','ENDED') AND ((\"Status\" = 'ENDED') = (\"EndedAt\" IS NOT NULL)) AND (\"Status\" NOT IN ('CONNECTING','CONNECTED') OR (\"ManagerUserId\" IS NOT NULL AND \"ManagerConnectionId\" IS NOT NULL)) AND \"Revision\" > 0");
        }
    }
}
