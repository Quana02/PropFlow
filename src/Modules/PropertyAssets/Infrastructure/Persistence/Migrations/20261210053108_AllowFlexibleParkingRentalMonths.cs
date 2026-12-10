using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AllowFlexibleParkingRentalMonths : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_space_usage_months",
                schema: "property_assets",
                table: "parking_spaces");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_purchase_usage",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_space_usage_months",
                schema: "property_assets",
                table: "parking_spaces",
                sql: "usage_months IS NULL OR (is_for_sale AND usage_months BETWEEN 1 AND 12)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_purchase_usage",
                schema: "property_assets",
                table: "parking_purchases",
                sql: "(usage_months IS NULL OR usage_months BETWEEN 1 AND 12) AND ((usage_starts_at IS NULL AND usage_ends_at IS NULL AND status NOT IN ('ACTIVE_USAGE','USAGE_ENDED')) OR (usage_months IS NOT NULL AND usage_starts_at IS NOT NULL AND usage_ends_at IS NOT NULL AND usage_ends_at > usage_starts_at AND status IN ('ACTIVE_USAGE','USAGE_ENDED') AND invoice_id IS NOT NULL))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_space_usage_months",
                schema: "property_assets",
                table: "parking_spaces");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_purchase_usage",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_space_usage_months",
                schema: "property_assets",
                table: "parking_spaces",
                sql: "usage_months IS NULL OR (is_for_sale AND usage_months IN (1,12))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_purchase_usage",
                schema: "property_assets",
                table: "parking_purchases",
                sql: "(usage_months IS NULL OR usage_months IN (1,12)) AND ((usage_starts_at IS NULL AND usage_ends_at IS NULL AND status NOT IN ('ACTIVE_USAGE','USAGE_ENDED')) OR (usage_months IS NOT NULL AND usage_starts_at IS NOT NULL AND usage_ends_at IS NOT NULL AND usage_ends_at > usage_starts_at AND status IN ('ACTIVE_USAGE','USAGE_ENDED') AND invoice_id IS NOT NULL))");
        }
    }
}
