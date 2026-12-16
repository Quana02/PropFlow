namespace PropFlow.Modules.Apartments.Contracts;

public sealed record ApartmentNoticeOwnership(Guid Id, Guid ResidentId, DateOnly StartDate);
public sealed record ApartmentNoticeReference(Guid Id, string UnitNumber, int FloorNumber, string Status,
    DateTimeOffset UpdatedAt, IReadOnlyList<ApartmentNoticeOwnership> Owners);

/// <summary>Apartment-owned, read-only context for private operational communication.</summary>
public interface IApartmentNoticeSource
{
    Task<ApartmentNoticeReference?> ReadAsync(Guid apartmentId, DateOnly date, CancellationToken ct);
}
