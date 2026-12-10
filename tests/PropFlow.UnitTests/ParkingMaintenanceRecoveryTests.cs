using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;

namespace PropFlow.UnitTests;

public sealed class ParkingMaintenanceRecoveryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Allocated_space_can_finish_maintenance_without_losing_allocation(bool sold)
    {
        var actor = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var shape = new ParkingShape(Guid.NewGuid(), "SPACE", "A01", 10, 10, 60, 80);
        var area = new ParkingArea("Fixture", actor, now);
        area.Save(area.Name, new ParkingDrawing(600, 400, [shape]), actor, now);
        area.Publish(actor, now);
        // Simulate a persisted completed purchase; listing transitions belong to ParkingSales.
        if (sold) typeof(ParkingSpace).GetProperty(nameof(ParkingSpace.ListingStatus))!
            .SetValue(area.Spaces.Single(), ParkingListingStatus.Sold);
        var listing = area.Spaces.Single().ListingStatus;
        area.ChangeSpace(shape.Id, "MAINTENANCE", actor, now, assignedUsage: !sold);
        Assert.Throws<ParkingFailure>(() => area.ChangeSpace(shape.Id, "IN_USE", actor, now, assignedUsage: !sold));
        area.ChangeSpace(shape.Id, "AVAILABLE", actor, now, assignedUsage: !sold);
        Assert.Equal("AVAILABLE", area.Spaces.Single().Status);
        Assert.Equal(listing, area.Spaces.Single().ListingStatus);
        Assert.Throws<ParkingFailure>(() => area.ChangeSpace(shape.Id, "IN_USE", actor, now, assignedUsage: !sold));
    }
}
