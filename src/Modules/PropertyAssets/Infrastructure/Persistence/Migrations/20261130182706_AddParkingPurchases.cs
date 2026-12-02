using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddParkingPurchases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_space_listing_status",
                schema: "property_assets",
                table: "parking_spaces");

            migrationBuilder.AddColumn<bool>(
                name: "is_for_sale",
                schema: "property_assets",
                table: "parking_spaces",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "parking_purchases",
                schema: "property_assets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    area_id = table.Column<Guid>(type: "uuid", nullable: false),
                    space_id = table.Column<Guid>(type: "uuid", nullable: false),
                    space_label = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    buyer_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    resident_id = table.Column<Guid>(type: "uuid", nullable: false),
                    apartment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    resident_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    price_vnd = table.Column<decimal>(type: "numeric(18,0)", precision: 18, scale: 0, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sold_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    signing_admin_id = table.Column<Guid>(type: "uuid", nullable: true),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    contract_ready = table.Column<bool>(type: "boolean", nullable: false),
                    reason = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    vehicle_plate = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: true),
                    staff_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    vehicle_verified = table.Column<bool>(type: "boolean", nullable: false),
                    handed_over = table.Column<bool>(type: "boolean", nullable: false),
                    vehicle_inside = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parking_purchases", x => x.id);
                    table.CheckConstraint("ck_parking_purchase_price", "price_vnd > 0");
                    table.CheckConstraint("ck_parking_purchase_release", "(released_at IS NOT NULL) = (status IN ('REJECTED','CANCELLED','EXPIRED'))");
                    table.CheckConstraint("ck_parking_purchase_sold", "(sold_at IS NOT NULL) = (status = 'SOLD') AND (status <> 'SOLD' OR invoice_id IS NOT NULL)");
                    table.CheckConstraint("ck_parking_purchase_state", "status IN ('REQUESTED','APPROVED','SIGNING','AWAITING_PAYMENT','SOLD','REJECTED','CANCELLED','EXPIRED')");
                    table.ForeignKey(
                        name: "FK_parking_purchases_parking_areas_area_id",
                        column: x => x.area_id,
                        principalSchema: "property_assets",
                        principalTable: "parking_areas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_parking_purchases_parking_spaces_space_id",
                        column: x => x.space_id,
                        principalSchema: "property_assets",
                        principalTable: "parking_spaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "parking_purchase_documents",
                schema: "property_assets",
                columns: table => new
                {
                    purchase_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pdf = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parking_purchase_documents", x => x.purchase_id);
                    table.CheckConstraint("ck_parking_purchase_pdf_size", "octet_length(pdf) BETWEEN 5 AND 8388608");
                    table.ForeignKey(
                        name: "FK_parking_purchase_documents_parking_purchases_purchase_id",
                        column: x => x.purchase_id,
                        principalSchema: "property_assets",
                        principalTable: "parking_purchases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_space_for_sale",
                schema: "property_assets",
                table: "parking_spaces",
                sql: "NOT is_for_sale OR (price_vnd IS NOT NULL AND price_vnd > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_space_listing_status",
                schema: "property_assets",
                table: "parking_spaces",
                sql: "listing_status IN ('AVAILABLE','PROCESSING','RESERVED','SOLD')");

            migrationBuilder.CreateIndex(
                name: "IX_parking_purchases_area_id",
                schema: "property_assets",
                table: "parking_purchases",
                column: "area_id");

            migrationBuilder.CreateIndex(
                name: "IX_parking_purchases_buyer_user_id_created_at",
                schema: "property_assets",
                table: "parking_purchases",
                columns: new[] { "buyer_user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_parking_purchases_space_id",
                schema: "property_assets",
                table: "parking_purchases",
                column: "space_id",
                unique: true,
                filter: "released_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_parking_purchases_staff_user_id_status",
                schema: "property_assets",
                table: "parking_purchases",
                columns: new[] { "staff_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_parking_purchases_status_expires_at",
                schema: "property_assets",
                table: "parking_purchases",
                columns: new[] { "status", "expires_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "parking_purchase_documents",
                schema: "property_assets");

            migrationBuilder.DropTable(
                name: "parking_purchases",
                schema: "property_assets");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_space_for_sale",
                schema: "property_assets",
                table: "parking_spaces");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parking_space_listing_status",
                schema: "property_assets",
                table: "parking_spaces");

            migrationBuilder.DropColumn(
                name: "is_for_sale",
                schema: "property_assets",
                table: "parking_spaces");

            migrationBuilder.AddCheckConstraint(
                name: "ck_parking_space_listing_status",
                schema: "property_assets",
                table: "parking_spaces",
                sql: "listing_status IN ('AVAILABLE','PROCESSING','SOLD')");
        }
    }
}
