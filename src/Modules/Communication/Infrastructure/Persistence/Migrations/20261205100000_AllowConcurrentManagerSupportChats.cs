using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PropFlow.Modules.Communication.Infrastructure.Persistence.Migrations;

public partial class AllowConcurrentManagerSupportChats : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_support_conversations_ManagerUserId", schema: "communication", table: "support_conversations");
        migrationBuilder.CreateIndex(name: "IX_support_conversations_ManagerUserId", schema: "communication", table: "support_conversations",
            column: "ManagerUserId", filter: "\"Status\" = 'ACTIVE'");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // PostgreSQL refuses this unique index if multiple active sessions exist.
        // Never close or delete resident conversations to force a downgrade.
        migrationBuilder.DropIndex(name: "IX_support_conversations_ManagerUserId", schema: "communication", table: "support_conversations");
        migrationBuilder.CreateIndex(name: "IX_support_conversations_ManagerUserId", schema: "communication", table: "support_conversations",
            column: "ManagerUserId", unique: true, filter: "\"Status\" = 'ACTIVE'");
    }
}
