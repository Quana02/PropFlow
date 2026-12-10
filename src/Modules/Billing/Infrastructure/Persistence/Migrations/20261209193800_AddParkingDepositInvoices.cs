using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PropFlow.Modules.Billing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddParkingDepositInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_invoices_apartment_unit_id_billing_period_start_billing_per~",
                schema: "billing",
                table: "invoices");

            migrationBuilder.CreateIndex(
                name: "IX_invoices_apartment_unit_id_billing_period_start_billing_per~",
                schema: "billing",
                table: "invoices",
                columns: new[] { "apartment_unit_id", "billing_period_start", "billing_period_end", "invoice_type" },
                unique: true,
                filter: "invoice_type NOT IN ('SERVICE_REQUEST','PARKING_PURCHASE','PARKING_USAGE','PARKING_DEPOSIT')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_invoices_apartment_unit_id_billing_period_start_billing_per~",
                schema: "billing",
                table: "invoices");

            migrationBuilder.CreateIndex(
                name: "IX_invoices_apartment_unit_id_billing_period_start_billing_per~",
                schema: "billing",
                table: "invoices",
                columns: new[] { "apartment_unit_id", "billing_period_start", "billing_period_end", "invoice_type" },
                unique: true,
                filter: "invoice_type NOT IN ('SERVICE_REQUEST','PARKING_PURCHASE','PARKING_USAGE')");
        }
    }
}
