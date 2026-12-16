using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.Residents.Contracts;
using PropFlow.Modules.Residents.Domain.ResidentApartments;
using PropFlow.Modules.Residents.Domain.Residents;
using PropFlow.Modules.Residents.Infrastructure.Persistence;

namespace PropFlow.Modules.Residents.Infrastructure;

public sealed class ResidentApartmentNoticeSource(ResidentsDbContext db) : IResidentApartmentNoticeSource
{
    public async Task<IReadOnlyList<ApartmentNoticeResident>> ReadAsync(Guid apartmentId,
        IReadOnlyCollection<Guid> ownerResidentIds, DateOnly date, CancellationToken ct)
    {
        var rows = await db.ResidentApartments.AsNoTracking().Where(x => x.ApartmentUnitId == apartmentId
            && x.Status == ResidencyStatus.ACTIVE && x.StartDate <= date && (x.EndDate == null || x.EndDate >= date))
            .OrderBy(x => x.Id).ToArrayAsync(ct);
        var ids = ownerResidentIds.Concat(rows.Select(x => x.ResidentId)).Distinct().ToArray();
        var people = await db.Residents.AsNoTracking().Where(x => ids.Contains(x.Id)).OrderBy(x => x.Id).ToArrayAsync(ct);
        return people.Select(person =>
        {
            var mine = rows.Where(x => x.ResidentId == person.Id).ToArray();
            var owner = ownerResidentIds.Contains(person.Id);
            // Same apartment-specific business rule as FE-01 account eligibility: owners, or tenant head of an unowned unit.
            var eligible = person.Status == ResidentStatus.ACTIVE && ResidentAccountRelationshipRule.Allows(owner, ownerResidentIds.Count > 0,
                mine.Any(x => x.HouseholdRole == HouseholdRole.HOUSEHOLD_HEAD && x.ResidencyType == ResidencyType.TENANT));
            return new ApartmentNoticeResident(person.Id, person.ResidentCode, person.FullName, person.UserId,
                person.Status.ToString(), person.UpdatedAt, owner, eligible,
                mine.Select(x => new ApartmentNoticeResidency(x.Id, x.ResidentId, x.HouseholdRole.ToString(),
                    x.ResidencyType.ToString(), x.HouseholdHeadResidencyId, x.RelationshipToHead?.ToString(), x.StartDate, x.EndDate)).ToArray());
        }).ToArray();
    }
}
