namespace PropFlow.Modules.Residents.Contracts;

public sealed record ApartmentNoticeResidency(Guid Id, Guid ResidentId, string HouseholdRole, string ResidencyType,
    Guid? HouseholdHeadResidencyId, string? RelationshipToHead, DateOnly StartDate, DateOnly? EndDate);
public sealed record ApartmentNoticeResident(Guid Id, string ResidentCode, string FullName, Guid? UserId,
    string Status, DateTimeOffset UpdatedAt, bool IsOwner, bool IsEligible,
    IReadOnlyList<ApartmentNoticeResidency> Residencies);

public interface IResidentApartmentNoticeSource
{
    Task<IReadOnlyList<ApartmentNoticeResident>> ReadAsync(Guid apartmentId, IReadOnlyCollection<Guid> ownerResidentIds,
        DateOnly date, CancellationToken ct);
}
