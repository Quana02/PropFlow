using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PropFlow.Modules.Communication.Domain.ApartmentNotices;

namespace PropFlow.Modules.Communication.Infrastructure.Persistence.Configurations;

public sealed class ApartmentNoticeConfiguration : IEntityTypeConfiguration<ApartmentNotice>
{
    public void Configure(EntityTypeBuilder<ApartmentNotice> b)
    {
        b.ToTable("apartment_notices"); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.Code).HasColumnName("code").HasMaxLength(40);
        b.Property(x => x.ApartmentId).HasColumnName("apartment_id");
        b.Property(x => x.UnitNumber).HasColumnName("unit_number").HasMaxLength(30);
        b.Property(x => x.FloorNumber).HasColumnName("floor_number");
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(200);
        b.Property(x => x.Content).HasColumnName("content").HasMaxLength(10000);
        b.Property(x => x.SenderUserId).HasColumnName("sender_user_id");
        b.Property(x => x.SenderName).HasColumnName("sender_name").HasMaxLength(150);
        b.Property(x => x.RequestId).HasColumnName("request_id");
        b.Property(x => x.PayloadHash).HasColumnName("payload_hash").HasMaxLength(64);
        b.Property(x => x.SnapshotJson).HasColumnName("snapshot_json").HasColumnType("jsonb");
        b.Property(x => x.TimeZoneId).HasColumnName("time_zone_id").HasMaxLength(100);
        b.Property(x => x.PublishedAt).HasColumnName("published_at");
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => new { x.SenderUserId, x.RequestId }).IsUnique();
        b.HasIndex(x => new { x.ApartmentId, x.PublishedAt });
    }
}

public sealed class ApartmentNoticeRecipientConfiguration : IEntityTypeConfiguration<ApartmentNoticeRecipient>
{
    public void Configure(EntityTypeBuilder<ApartmentNoticeRecipient> b)
    {
        b.ToTable("apartment_notice_recipients"); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.NoticeId).HasColumnName("notice_id");
        b.Property(x => x.ResidentId).HasColumnName("resident_id");
        b.Property(x => x.UserId).HasColumnName("user_id");
        b.Property(x => x.NotificationId).HasColumnName("notification_id");
        b.Property(x => x.ProtectedEmail).HasColumnName("protected_email");
        b.Property(x => x.EmailHash).HasColumnName("email_hash").HasMaxLength(64);
        b.Property(x => x.EmailStatus).HasColumnName("email_status").HasMaxLength(20);
        b.Property(x => x.EmailReason).HasColumnName("email_reason").HasMaxLength(80);
        b.Property(x => x.Attempts).HasColumnName("attempts");
        b.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at");
        b.Property(x => x.LeaseUntil).HasColumnName("lease_until");
        b.Property(x => x.AcceptedAt).HasColumnName("accepted_at");
        b.HasIndex(x => new { x.NoticeId, x.UserId }).IsUnique();
        b.HasIndex(x => x.NotificationId).IsUnique();
        b.HasIndex(x => new { x.EmailStatus, x.NextAttemptAt });
        b.HasOne<ApartmentNotice>().WithMany().HasForeignKey(x => x.NoticeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Domain.Notifications.Notification>().WithMany().HasForeignKey(x => x.NotificationId).OnDelete(DeleteBehavior.Restrict);
    }
}
