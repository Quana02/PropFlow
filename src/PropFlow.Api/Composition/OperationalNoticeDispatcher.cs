using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.Administration.Infrastructure.Persistence;
using PropFlow.Modules.Authentication.Infrastructure.Persistence;
using PropFlow.Modules.Communication.Application;
using PropFlow.Modules.Maintenance.Domain.MaintenanceAssignments;
using PropFlow.Modules.Maintenance.Infrastructure.Persistence;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;
using PropFlow.Shared.Messaging;
using PropFlow.Shared;

namespace PropFlow.Api.Composition;
public sealed class OperationalNoticeDispatcher(PropertyAssetsDbContext assets, MaintenanceDbContext maintenance,
    AuthenticationDbContext accounts, AdministrationDbContext administration, IFinanceNotificationStore notifications,
    IMaintenanceAssetSource assetNames, ILogger<OperationalNoticeDispatcher> logger, TimeProvider? clock = null,
    WorkflowNotificationDelivery? workflow = null, IServiceScopeFactory? scopes = null)
{
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();
    public Task DispatchAssetsAsync(CancellationToken ct) => DispatchAsync(assets, assets.ResidentEvents, 71241004, ct);
    public Task DispatchMaintenanceAsync(CancellationToken ct) => DispatchAsync(maintenance, maintenance.ResidentEvents, 71241005, ct);
    private async Task DispatchAsync(DbContext db, DbSet<OutboxEvent> events, int lockId, CancellationToken ct)
    {
        // The source outbox and Communication may share the scoped connection.
        // Use a separate scope for idempotent delivery while holding the source lock.
        using var deliveryScope = scopes?.CreateScope();
        var deliveryServices = deliveryScope?.ServiceProvider;
        var publisher = deliveryServices?.GetRequiredService<IFinanceNotificationStore>() ?? notifications;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockId})", ct);
        var now = Now;
        var pending = await events.Where(x => x.Status == "Pending" && x.NextAttemptAt <= now).OrderBy(x => x.CreatedAt).Take(10).ToArrayAsync(ct);
        foreach (var item in pending) {
            try {
                if (item.Version == 1 && item.Name == MaintenanceAssignmentNotice.EventName)
                {
                    var notice = JsonSerializer.Deserialize<MaintenanceAssignmentNotice>(item.Payload)!;
                    var taskLock = IdentifierCodeNormalizer.AdvisoryLockKey(MaintenanceTaskLock.Scope(item.SourceId));
                    await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({taskLock})", ct);
                    var stillAssigned = await maintenance.MaintenanceAssignments.AsNoTracking().AnyAsync(assignment =>
                        assignment.MaintenanceTaskId == item.SourceId && assignment.StaffUserId == notice.StaffUserId &&
                        (assignment.Status == AssignmentStatus.ASSIGNED || assignment.Status == AssignmentStatus.IN_PROGRESS) &&
                        (notice.AssignmentId != null ? assignment.Id == notice.AssignmentId : assignment.AssignedAt == item.CreatedAt), ct);
                    if (!stillAssigned)
                    {
                        item.Delivered(Now);
                        continue;
                    }
                    var delivery = deliveryServices?.GetRequiredService<WorkflowNotificationDelivery>() ?? workflow
                        ?? throw new InvalidOperationException("Workflow notification delivery is unavailable.");
                    await delivery.PublishAssignmentAsync(item, notice.ManagerUserId, notice.StaffUserId,
                        "MAINTENANCE", $"/my-maintenance?taskId={item.SourceId}", ct);
                    item.Delivered(Now);
                    continue;
                }
                if (item.Version == 1 && item.Name == ParkingSales.UsageRenewalReminderEvent)
                {
                    using var reminder = JsonDocument.Parse(item.Payload);
                    var end = reminder.RootElement.GetProperty("EndsAt").GetDateTimeOffset();
                    var agreement = await assets.Set<ParkingPurchase>().AsNoTracking().SingleOrDefaultAsync(p =>
                        p.Id == item.SourceId && p.Status == ParkingPurchaseStatus.ActiveUsage && p.UsageEndsAt == end, ct);
                    if (agreement is not null && end > Now)
                        await publisher.PublishAsync(new(item.Id, agreement.BuyerUserId, null, "Ô đỗ sắp hết hạn sử dụng",
                            $"Ô {agreement.SpaceLabel} sắp hết hạn. Mở danh sách ô đỗ của bạn để kiểm tra thời hạn và gia hạn.",
                            "", "PARKING_USAGE", agreement.Id, "/resident/parking/purchases"), ct);
                    item.Delivered(Now);
                    continue;
                }
                if (item.Version == 1 && item.Name == ParkingSales.DepositDeadlineReminderEvent)
                {
                    using var reminder = JsonDocument.Parse(item.Payload);
                    var deadline = reminder.RootElement.GetProperty("Deadline").GetDateTimeOffset();
                    var request = await assets.Set<ParkingPurchase>().AsNoTracking().SingleOrDefaultAsync(p =>
                        p.Id == item.SourceId && p.DepositVnd != null && (p.PaymentDueAt ?? p.ExpiresAt) == deadline &&
                        (p.Status == ParkingPurchaseStatus.Requested || p.Status == ParkingPurchaseStatus.Approved ||
                            p.Status == ParkingPurchaseStatus.Signing || p.Status == ParkingPurchaseStatus.AwaitingPayment), ct);
                    if (request is not null && deadline > Now)
                        await publisher.PublishAsync(new(item.Id, request.BuyerUserId, null, "Lượt đặt cọc ô đỗ sắp hết hạn",
                            $"Lượt đặt cọc ô {request.SpaceLabel} sắp hết hạn. Mở yêu cầu để kiểm tra thời hạn và hoàn tất bước đang chờ.",
                            "", "PARKING_USAGE", request.Id, "/resident/parking/purchases"), ct);
                    item.Delivered(Now);
                    continue;
                }
                if (item.Version != 1 || item.Name is not ("AssetAvailabilityChanged" or "MaintenanceWorkStatusChanged" or ParkingSales.SaleOpenedEvent))
                    throw new InvalidOperationException("Unsupported operational notification event.");
                using var document = JsonDocument.Parse(item.Payload);
                var payload = document.RootElement;
                var title = payload.GetProperty("Title").GetString()!;
                var message = payload.GetProperty("Message").GetString()!;
                var sourceType = "ASSET_STATUS";
                var actionPath = "/resident?tab=notifications";
                if (item.Name == ParkingSales.SaleOpenedEvent)
                {
                    var areaId = payload.GetProperty("AreaId").GetGuid();
                    var canBuy = await assets.Set<ParkingArea>().AsNoTracking().AnyAsync(area =>
                        area.Id == areaId && area.ArchivedAt == null && area.PublishedJson != null &&
                        area.Spaces.Any(space => space.Id == item.SourceId && !space.Archived && space.IsForSale
                            && space.Status == "AVAILABLE" && space.ListingStatus == ParkingListingStatus.Available && space.PriceVnd > 0), ct);
                    if (!canBuy)
                    {
                        item.Delivered(Now);
                        continue;
                    }
                    sourceType = "PARKING_SALE";
                    actionPath = $"/resident/parking?area={areaId}";
                }
                else if (item.Name == "MaintenanceWorkStatusChanged") {
                    sourceType = "MAINTENANCE";
                    var equipmentId = payload.GetProperty("EquipmentId"); var facilityId = payload.GetProperty("FacilityId");
                    var asset = equipmentId.ValueKind == JsonValueKind.String ? await assetNames.GetEquipmentAsync(equipmentId.GetGuid(), ct)
                        : facilityId.ValueKind == JsonValueKind.String ? await assetNames.GetFacilityAsync(facilityId.GetGuid(), ct) : null;
                    if (asset is not null) message = $"{asset.Name} ({asset.Code}){(string.IsNullOrWhiteSpace(asset.LocationDescription) ? "" : ", vị trí " + asset.LocationDescription)}. " + message;
                }
                await ResidentBroadcastDelivery.PublishAsync(
                    deliveryServices?.GetRequiredService<AuthenticationDbContext>() ?? accounts,
                    deliveryServices?.GetRequiredService<AdministrationDbContext>() ?? administration,
                    publisher, item.Id, item.SourceId, sourceType, title, message, ct, actionPath);
                item.Delivered(Now);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) {
                item.Failed(ex.GetType().Name, Now);
                logger.LogWarning("Operational event {EventId}: {Status}, attempt {Attempt} ({ErrorType}).", item.Id, item.Status, item.Attempts, ex.GetType().Name);
            }
        }
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
}
