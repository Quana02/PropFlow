using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Persistence.Configurations;

public sealed class ParkingPurchaseConfiguration : IEntityTypeConfiguration<ParkingPurchase>
{
    public void Configure(EntityTypeBuilder<ParkingPurchase> builder)
    {
        builder.ToTable("parking_purchases", table =>
        {
            table.HasCheckConstraint("ck_parking_purchase_price", "price_vnd > 0");
            table.HasCheckConstraint("ck_parking_purchase_state", "status IN ('REQUESTED','APPROVED','SIGNING','AWAITING_PAYMENT','SOLD','ACTIVE_USAGE','USAGE_ENDED','REJECTED','CANCELLED','EXPIRED')");
            table.HasCheckConstraint("ck_parking_purchase_release", "(released_at IS NOT NULL) = (status IN ('REJECTED','CANCELLED','EXPIRED','USAGE_ENDED'))");
            table.HasCheckConstraint("ck_parking_purchase_usage", "(usage_months IS NULL OR usage_months BETWEEN 1 AND 12) AND ((usage_starts_at IS NULL AND usage_ends_at IS NULL AND status NOT IN ('ACTIVE_USAGE','USAGE_ENDED')) OR (usage_months IS NOT NULL AND usage_starts_at IS NOT NULL AND usage_ends_at IS NOT NULL AND usage_ends_at > usage_starts_at AND status IN ('ACTIVE_USAGE','USAGE_ENDED') AND invoice_id IS NOT NULL))");
            table.HasCheckConstraint("ck_parking_purchase_sold", "(sold_at IS NOT NULL) = (status = 'SOLD') AND (status <> 'SOLD' OR invoice_id IS NOT NULL)");
            table.HasCheckConstraint("ck_parking_purchase_deposit", "deposit_paid_vnd >= 0 AND ((deposit_vnd IS NULL AND deposit_paid_vnd = 0) OR (deposit_vnd > 0 AND deposit_vnd < price_vnd AND deposit_paid_vnd <= deposit_vnd)) AND (deposit_refund_vnd IS NULL OR (deposit_closed_at IS NOT NULL AND deposit_refund_vnd >= 0 AND deposit_refund_vnd <= deposit_paid_vnd))");
        });
        builder.HasKey(purchase => purchase.Id);
        builder.HasOne<ParkingSpace>().WithMany().HasForeignKey(purchase => purchase.SpaceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ParkingArea>().WithMany().HasForeignKey(purchase => purchase.AreaId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(purchase => purchase.SpaceId).IsUnique().HasFilter("released_at IS NULL");
        builder.HasIndex(purchase => new { purchase.BuyerUserId, purchase.CreatedAt });
        builder.HasIndex(purchase => new { purchase.Status, purchase.ExpiresAt });
        builder.HasIndex(purchase => new { purchase.StaffUserId, purchase.Status });
        builder.HasIndex(purchase => new { purchase.Status, purchase.UsageEndsAt });
        builder.Property(purchase => purchase.PriceVnd).HasPrecision(18, 0);
        builder.Property(purchase => purchase.Terms).HasMaxLength(ParkingOfferTerms.MaxLength).HasDefaultValue(ParkingOfferTerms.Default);
        builder.Property(purchase => purchase.DepositVnd).HasPrecision(18, 0);
        builder.Property(purchase => purchase.DepositPaidVnd).HasPrecision(18, 0).HasDefaultValue(0m);
        builder.Property(purchase => purchase.DepositRefundVnd).HasPrecision(18, 0);
        builder.Property(purchase => purchase.DepositRefundReference).HasMaxLength(400);
        builder.HasIndex(purchase => purchase.DepositInvoiceId).IsUnique();
        builder.Property(purchase => purchase.SpaceLabel).HasMaxLength(80);
        builder.Property(purchase => purchase.ResidentName).HasMaxLength(200);
        builder.Property(purchase => purchase.VehiclePlate).HasMaxLength(14);
        builder.Property(purchase => purchase.Reason).HasMaxLength(400);
        builder.Property(purchase => purchase.Status).HasMaxLength(24);
        Names.Apply(builder);
    }
}

public sealed class ParkingUsageRenewalConfiguration : IEntityTypeConfiguration<ParkingUsageRenewal>
{
    public void Configure(EntityTypeBuilder<ParkingUsageRenewal> builder)
    {
        builder.ToTable("parking_usage_renewals", table =>
        {
            table.HasCheckConstraint("ck_parking_usage_renewal_period", "ends_at > starts_at");
            table.HasCheckConstraint("ck_parking_usage_renewal_status", "status IN ('PENDING','PAID','EXPIRED') AND (status <> 'PAID' OR invoice_id IS NOT NULL)");
        });
        builder.HasKey(renewal => renewal.Id);
        builder.HasOne<ParkingPurchase>().WithMany().HasForeignKey(renewal => renewal.PurchaseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(renewal => new { renewal.PurchaseId, renewal.StartsAt }).IsUnique();
        builder.HasIndex(renewal => renewal.InvoiceId).IsUnique();
        builder.Property(renewal => renewal.Status).HasMaxLength(16);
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
