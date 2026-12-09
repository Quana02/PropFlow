using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddParkingDepositsAndTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "deposit_vnd",
                schema: "property_assets",
                table: "parking_spaces",
                type: "numeric(18,0)",
                precision: 18,
                scale: 0,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "terms",
                schema: "property_assets",
                table: "parking_spaces",
                type: "character varying(600)",
                maxLength: 600,
                nullable: false,
                defaultValue: "Ô được giữ trong 48 giờ kể từ khi đăng ký. Chủ đầu tư xử lý yêu cầu và gửi hợp đồng.");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "deposit_closed_at",
                schema: "property_assets",
                table: "parking_purchases",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "deposit_invoice_id",
                schema: "property_assets",
                table: "parking_purchases",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "deposit_paid_vnd",
                schema: "property_assets",
                table: "parking_purchases",
                type: "numeric(18,0)",
                precision: 18,
                scale: 0,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "deposit_refund_reference",
                schema: "property_assets",
                table: "parking_purchases",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "deposit_refund_vnd",
                schema: "property_assets",
                table: "parking_purchases",
                type: "numeric(18,0)",
                precision: 18,
                scale: 0,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "deposit_reminded_for",
                schema: "property_assets",
                table: "parking_purchases",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "deposit_vnd",
                schema: "property_assets",
                table: "parking_purchases",
                type: "numeric(18,0)",
                precision: 18,
                scale: 0,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "terms",
                schema: "property_assets",
                table: "parking_purchases",
                type: "character varying(600)",
                maxLength: 600,
                nullable: false,
                defaultValue: "Ô được giữ trong 48 giờ kể từ khi đăng ký. Chủ đầu tư xử lý yêu cầu và gửi hợp đồng.");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_space_deposit",
                schema: "property_assets",
                table: "parking_spaces",
                sql: "deposit_vnd IS NULL OR (price_vnd IS NOT NULL AND deposit_vnd > 0 AND deposit_vnd < price_vnd)");

            migrationBuilder.CreateIndex(
                name: "IX_parking_purchases_deposit_invoice_id",
                schema: "property_assets",
                table: "parking_purchases",
                column: "deposit_invoice_id",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_purchase_deposit",
                schema: "property_assets",
                table: "parking_purchases",
                sql: "deposit_paid_vnd >= 0 AND ((deposit_vnd IS NULL AND deposit_paid_vnd = 0) OR (deposit_vnd > 0 AND deposit_vnd < price_vnd AND deposit_paid_vnd <= deposit_vnd)) AND (deposit_refund_vnd IS NULL OR (deposit_closed_at IS NOT NULL AND deposit_refund_vnd >= 0 AND deposit_refund_vnd <= deposit_paid_vnd))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_space_deposit",
                schema: "property_assets",
                table: "parking_spaces");

            migrationBuilder.DropIndex(
                name: "IX_parking_purchases_deposit_invoice_id",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_purchase_deposit",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "deposit_vnd",
                schema: "property_assets",
                table: "parking_spaces");

            migrationBuilder.DropColumn(
                name: "terms",
                schema: "property_assets",
                table: "parking_spaces");

            migrationBuilder.DropColumn(
                name: "deposit_closed_at",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "deposit_invoice_id",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "deposit_paid_vnd",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "deposit_refund_reference",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "deposit_refund_vnd",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "deposit_reminded_for",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "deposit_vnd",
                schema: "property_assets",
                table: "parking_purchases");

            migrationBuilder.DropColumn(
                name: "terms",
                schema: "property_assets",
                table: "parking_purchases");
        }
    }
}
