using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddParkingUsageTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_purchase_release",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_purchase_state",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.AddColumn<int>(
                name: "usage_months",
                schema: "property_assets",
                table: "parking_spaces",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "payment_due_at",
                schema: "property_assets",
                table: "parking_purchases",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "renewal_reminded_for",
                schema: "property_assets",
                table: "parking_purchases",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "usage_ends_at",
                schema: "property_assets",
                table: "parking_purchases",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "usage_months",
                schema: "property_assets",
                table: "parking_purchases",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "usage_starts_at",
                schema: "property_assets",
                table: "parking_purchases",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "parking_usage_renewals",
                schema: "property_assets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    purchase_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parking_usage_renewals", x => x.id);
                    table.CheckConstraint("ck_parking_usage_renewal_period", "ends_at > starts_at");
                    table.CheckConstraint("ck_parking_usage_renewal_status", "status IN ('PENDING','PAID','EXPIRED') AND (status <> 'PAID' OR invoice_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_parking_usage_renewals_parking_purchases_purchase_id",
                        column: x => x.purchase_id,
                        principalSchema: "property_assets",
                        principalTable: "parking_purchases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_space_usage_months",
                schema: "property_assets",
                table: "parking_spaces",
                sql: "usage_months IS NULL OR (is_for_sale AND usage_months IN (1,12))");

            migrationBuilder.CreateIndex(
                name: "IX_parking_purchases_status_usage_ends_at",
                schema: "property_assets",
                table: "parking_purchases",
                columns: new[] { "status", "usage_ends_at" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_purchase_release",
                schema: "property_assets",
                table: "parking_purchases",
                sql: "(released_at IS NOT NULL) = (status IN ('REJECTED','CANCELLED','EXPIRED','USAGE_ENDED'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_purchase_state",
                schema: "property_assets",
                table: "parking_purchases",
                sql: "status IN ('REQUESTED','APPROVED','SIGNING','AWAITING_PAYMENT','SOLD','ACTIVE_USAGE','USAGE_ENDED','REJECTED','CANCELLED','EXPIRED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_purchase_usage",
                schema: "property_assets",
                table: "parking_purchases",
                sql: "(usage_months IS NULL OR usage_months IN (1,12)) AND ((usage_starts_at IS NULL AND usage_ends_at IS NULL AND status NOT IN ('ACTIVE_USAGE','USAGE_ENDED')) OR (usage_months IS NOT NULL AND usage_starts_at IS NOT NULL AND usage_ends_at IS NOT NULL AND usage_ends_at > usage_starts_at AND status IN ('ACTIVE_USAGE','USAGE_ENDED') AND invoice_id IS NOT NULL))");

            migrationBuilder.CreateIndex(
                name: "IX_parking_usage_renewals_invoice_id",
                schema: "property_assets",
                table: "parking_usage_renewals",
                column: "invoice_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_parking_usage_renewals_purchase_id_starts_at",
                schema: "property_assets",
                table: "parking_usage_renewals",
                columns: new[] { "purchase_id", "starts_at" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "parking_usage_renewals",
                schema: "property_assets");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_space_usage_months",
                schema: "property_assets",
                table: "parking_spaces");

            migrationBuilder.DropIndex(
                name: "IX_parking_purchases_status_usage_ends_at",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_purchase_release",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_purchase_state",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_purchase_usage",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "usage_months",
                schema: "property_assets",
                table: "parking_spaces");

            migrationBuilder.DropColumn(
                name: "payment_due_at",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "renewal_reminded_for",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "usage_ends_at",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "usage_months",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "usage_starts_at",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_purchase_release",
                schema: "property_assets",
                table: "parking_purchases",
                sql: "(released_at IS NOT NULL) = (status IN ('REJECTED','CANCELLED','EXPIRED'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_purchase_state",
                schema: "property_assets",
                table: "parking_purchases",
                sql: "status IN ('REQUESTED','APPROVED','SIGNING','AWAITING_PAYMENT','SOLD','REJECTED','CANCELLED','EXPIRED')");

        }
    }
}
