using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PropFlow.Modules.PropertyAssets.Domain.Parking;

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Persistence.Configurations;

public sealed class ParkingPurchaseConfiguration : IEntityTypeConfiguration<ParkingPurchase>
{
    public void Configure(EntityTypeBuilder<ParkingPurchase> builder)
    {
        builder.ToTable("parking_purchases", table =>
        {
            table.HasCheckConstraint("ck_parking_purchase_price", "price_vnd > 0");
            table.HasCheckConstraint("ck_parking_purchase_state", "status IN ('REQUESTED','APPROVED','SIGNING','AWAITING_PAYMENT','SOLD','REJECTED','CANCELLED','EXPIRED')");
            table.HasCheckConstraint("ck_parking_purchase_release", "(released_at IS NOT NULL) = (status IN ('REJECTED','CANCELLED','EXPIRED'))");
            table.HasCheckConstraint("ck_parking_purchase_sold", "(sold_at IS NOT NULL) = (status = 'SOLD') AND (status <> 'SOLD' OR invoice_id IS NOT NULL)");
        });
        builder.HasKey(purchase => purchase.Id);
        builder.HasOne<ParkingSpace>().WithMany().HasForeignKey(purchase => purchase.SpaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ParkingArea>().WithMany().HasForeignKey(purchase => purchase.AreaId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(purchase => purchase.SpaceId).IsUnique().HasFilter("released_at IS NULL");
        builder.HasIndex(purchase => new { purchase.BuyerUserId, purchase.CreatedAt });
        builder.HasIndex(purchase => new { purchase.Status, purchase.ExpiresAt });
        builder.HasIndex(purchase => new { purchase.StaffUserId, purchase.Status });
        builder.Property(purchase => purchase.PriceVnd).HasPrecision(18, 0);
        builder.Property(purchase => purchase.SpaceLabel).HasMaxLength(80);
        builder.Property(purchase => purchase.ResidentName).HasMaxLength(200);
        builder.Property(purchase => purchase.VehiclePlate).HasMaxLength(14);
        builder.Property(purchase => purchase.Reason).HasMaxLength(400);
        builder.Property(purchase => purchase.Status).HasMaxLength(24);
        Names.Apply(builder);
    }
}

public sealed class ParkingPurchaseDocumentConfiguration : IEntityTypeConfiguration<ParkingPurchaseDocument>
{
    public void Configure(EntityTypeBuilder<ParkingPurchaseDocument> builder)
    {
        builder.ToTable("parking_purchase_documents", table =>
            table.HasCheckConstraint("ck_parking_purchase_pdf_size", "octet_length(pdf) BETWEEN 5 AND 8388608"));
        builder.HasKey(document => document.PurchaseId);
        builder.HasOne<ParkingPurchase>().WithOne().HasForeignKey<ParkingPurchaseDocument>(document => document.PurchaseId).OnDelete(DeleteBehavior.Cascade);
        Names.Apply(builder);
    }
}
