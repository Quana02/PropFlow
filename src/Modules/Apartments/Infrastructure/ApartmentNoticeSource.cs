using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.Apartments.Contracts;
using PropFlow.Modules.Apartments.Infrastructure.Persistence;

namespace PropFlow.Modules.Apartments.Infrastructure;

public sealed class ApartmentNoticeSource(ApartmentsDbContext db) : IApartmentNoticeSource
{
    public async Task<ApartmentNoticeReference?> ReadAsync(Guid apartmentId, DateOnly date, CancellationToken ct)
    {
        var unit = await db.ApartmentUnits.AsNoTracking().SingleOrDefaultAsync(x => x.Id == apartmentId, ct);
        if (unit is null) return null;
        var owners = await db.ApartmentOwnerships.AsNoTracking()
            .Where(x => x.ApartmentUnitId == apartmentId && x.StartDate <= date && x.EndDate == null)
            .OrderBy(x => x.Id).Select(x => new ApartmentNoticeOwnership(x.Id, x.OwnerResidentId, x.StartDate)).ToArrayAsync(ct);
        return new(unit.Id, unit.UnitNumber, unit.FloorNumber, unit.Status.ToString(), unit.UpdatedAt, owners);
    }
}
